using EditorToolKit;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    /// <summary>
    /// 장비 조립 창. 프로젝트 페이지와 공용 자료 편집을 한 창의 탭으로 둔다.
    /// 여기에는 자료·저장을, View 파일에는 그리기를 둔다.
    /// </summary>
    public partial class EquipmentInfoWindowEditor : EditorWindow
    {
        // ── 범용 모듈 ──
        private EditorViewport viewport = new EditorViewport();
        private EditorGizmoRenderer gizmo = new EditorGizmoRenderer();
        private EquipmentPageFrame frame;

        // ── 탭 ──
        enum MainTab { Assembly, Workshop }
        private MainTab currentTab;
        private readonly List<IEquipmentProjectPage> projectPageList = new List<IEquipmentProjectPage>();
        private string[] projectTitleArray;
        private int projectPageIndex;

        // ── 데이터 ──
        private List<EquipmentInfo> dataList = new List<EquipmentInfo>();
        private List<PartInfo> partDataList = new List<PartInfo>();

        // ── 조립 상태 ──
        private EquipmentInfo selectedEquipment; // 조립 프로젝트 (.equipment 파일)
        private PartInfo selectedCore;           // 코어 파츠 (조립 시작점)
        private Dictionary<string, PartInfo> equipped = new Dictionary<string, PartInfo>();
        private Dictionary<string, Transform> equippedPartTransforms = new Dictionary<string, Transform>();
        private string selectedSlotId;
        private readonly HashSet<string> treeCollapsed = new HashSet<string>();
        private string asmSnapshot;
        private bool asmIsDirty => CountAssemblyChanges() > 0;

        // ── 조립 computed 캐시 ──
        private bool needRecompute = true;
        private List<EquipmentStatModifier> partModifiers = new List<EquipmentStatModifier>();

        // ── 워크숍 상태 ──
        private static PartInfo mainEquipment;
        private SerializedObject mainSerializedObj;
        private PartInfo wsShown;    // 지금 열려 있는 파츠. 스크립트를 새로 읽어도 남는다
        private PartInfo wsSaved;    // 저장된 값을 가진 사본(고친 값을 가려낼 때 쓴다)
        private SerializedObject wsSavedObj;
        private readonly List<string> wsChanges = new List<string>();
        private int wsSelectedSlotIdx = -1;
        private string wsSnapshot;
        private bool wsIsDirty => wsChanges.Count > 0;

        // ── 상태표시 ──
        private string lastLogMessage = "";
        private double lastLogTime;
        // 펼침 목록의 결과는 그리는 도중에 오지 않으므로 다음 그리기 처음에 넣는다
        private System.Action pending;

        // ── Renderer 프리팹 피커 ──
        private int visualPrefabPickerControlId;

        private static readonly Color RequiredColor = new Color(1f, 0.6f, 0.2f);

        // ── 경로 ──
        private const string PARTS_SAVE_FOLDER = "Assets/Data/EQ/Parts";

        [MenuItem("lLcroweTool/EquipmentTool/EquipmentInfoWindowEditor")]
        public static void ShowWindow()
        {
            var window = GetWindow<EquipmentInfoWindowEditor>();
            window.titleContent = new GUIContent("장비 어셈블러");
            window.minSize = new Vector2(980, 560);
        }

        public static void SetLoadData(PartInfo data)
        {
            mainEquipment = data;
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            DiscoverProjectPages();
            RefreshDataList();

            // 범용 모듈 초기화
            viewport.Initialize();
            viewport.onRepaint = Repaint;
            gizmo.Initialize(viewport);

            frame = new EquipmentPageFrame(OpenPage);
            InitializeView();
            Undo.undoRedoPerformed += OnUndoRedo;

            // 스크립트를 새로 읽으면 장착 표는 사라지고 고른 것만 남는다
            if (mainEquipment == null) mainEquipment = wsShown;
            if (selectedEquipment != null) LoadAssemblyState();
            if (wsShown != null) RebuildSavedPart();
            RebuildPreview();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            if (wsSaved != null) DestroyImmediate(wsSaved);
            foreach (IEquipmentProjectPage page in projectPageList)
            {
                try { page.Dispose(); }
                catch (System.Exception exception) { Debug.LogException(exception); }
            }
            projectPageList.Clear();
            viewport.Dispose();
        }

        private void DiscoverProjectPages()
        {
            foreach (System.Type type in TypeCache.GetTypesDerivedFrom<IEquipmentProjectPage>())
            {
                if (type.IsAbstract || type.ContainsGenericParameters) continue;
                try { projectPageList.Add((IEquipmentProjectPage)System.Activator.CreateInstance(type, true)); }
                catch (System.Exception exception) { Debug.LogException(exception); }
            }
            projectPageList.Sort((left, right) => left.Order != right.Order
                ? left.Order.CompareTo(right.Order) : string.CompareOrdinal(left.Title, right.Title));
            projectTitleArray = new string[projectPageList.Count + 1];
            for (int index = 0; index < projectPageList.Count; index++)
                projectTitleArray[index] = projectPageList[index].Title;
            projectTitleArray[projectPageList.Count] = "공용";
            projectPageIndex = Mathf.Min(projectPageIndex, projectPageList.Count);
        }

        private void OpenPage(int index)
        {
            GUI.FocusControl(null);
            projectPageIndex = index;
        }

        private bool IsProjectAsset(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            foreach (IEquipmentProjectPage page in projectPageList)
                if (page is IEquipmentProjectAssetScope scope && scope.OwnsAsset(path)) return true;
            return false;
        }

        private bool CanWriteCommonAsset(string path)
        {
            if (!IsProjectAsset(path)) return true;
            EditorUtility.DisplayDialog("저장 위치 확인", "이 폴더의 자료는 전용 탭에서 편집합니다. 공용 자료는 다른 폴더에 저장하세요.", "확인");
            return false;
        }

        private void OnFocus()
        {
            RefreshDataList();
        }

        private void RefreshDataList()
        {
            dataList.Clear();
            string[] guids = AssetDatabase.FindAssets($"t:{nameof(EquipmentInfo)}");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (IsProjectAsset(path)) continue;
                var asset = AssetDatabase.LoadAssetAtPath<EquipmentInfo>(path);
                if (asset != null) dataList.Add(asset);
            }

            partDataList.Clear();
            string[] partGuids = AssetDatabase.FindAssets($"t:{nameof(PartInfo)}");
            for (int i = 0; i < partGuids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(partGuids[i]);
                if (IsProjectAsset(path)) continue;
                var asset = AssetDatabase.LoadAssetAtPath<PartInfo>(path);
                if (asset != null) partDataList.Add(asset);
            }
        }

        private void AddLog(string message)
        {
            lastLogMessage = $"{message}  {System.DateTime.Now:HH:mm:ss}";
            lastLogTime = EditorApplication.timeSinceStartup;
        }

        // ============================
        // OnGUI
        // ============================

        private void OnGUI()
        {
            if (Event.current.type == EventType.MouseMove) Repaint();
            var area = new Rect(0f, 0f, position.width, position.height);
            frame.SetTabs(projectTitleArray, projectPageIndex);
            if (projectPageIndex < projectPageList.Count)
            {
                IEquipmentProjectPage page = projectPageList[projectPageIndex];
                if (page is IEquipmentProjectLayoutPage laidOut)
                {
                    laidOut.Draw(area, frame);
                    return;
                }
                var bar = new Rect(10f, 8f, Mathf.Min(position.width - 20f, 120f * projectTitleArray.Length), ToolButtons.Height);
                frame.DrawTabs(ref bar);
                GUILayout.Space(ToolButtons.Height + 16f);
                page.Draw();
                return;
            }

            // 외부에서 SetLoadData로 넘기거나 선택 후 전용 폴더로 옮긴 원본도 공용 편집 대상에서 제외.
            if (mainEquipment != null && IsProjectAsset(AssetDatabase.GetAssetPath(mainEquipment)))
                mainEquipment = null;
            if (selectedEquipment != null && IsProjectAsset(AssetDatabase.GetAssetPath(selectedEquipment)))
            {
                selectedEquipment = null;
                selectedCore = null;
                equipped.Clear();
            }

            if (pending != null && Event.current.type == EventType.Layout)
            {
                System.Action action = pending;
                pending = null;
                action();
            }
            if (mainEquipment != wsShown) OpenWorkshopPart(mainEquipment);
            if (needRecompute && selectedCore != null)
            {
                RecomputeStats();
                needRecompute = false;
            }

            HandleVisualPrefabPicker();
            DrawCommonPage(area);
            HandleKeyboardInput();
        }

        private void OnUndoRedo()
        {
            if (mainEquipment != null)
            {
                CountWorkshopChanges();
                if (currentTab == MainTab.Workshop) RebuildWorkshopPreview();
            }
            Repaint();
        }

        private void SetTab(MainTab next)
        {
            if (next == currentTab) return;
            GUI.FocusControl(null);
            currentTab = next;
            RebuildPreview();
        }

        private void RebuildPreview()
        {
            if (currentTab == MainTab.Assembly) RebuildAssemblyPreview();
            else RebuildWorkshopPreview();
        }

        /// <summary>저장된 조립과 다른 자리 수. 코어가 바뀐 것도 하나로 센다.</summary>
        private int CountAssemblyChanges()
        {
            if (selectedEquipment == null) return 0;
            int count = selectedEquipment.assembledCore != selectedCore ? 1 : 0, known = 0;
            foreach (SlotPartEntry entry in selectedEquipment.assembledParts ?? System.Array.Empty<SlotPartEntry>())
            {
                if (string.IsNullOrEmpty(entry.slotId) || entry.equippedPart == null) continue;
                if (!equipped.TryGetValue(entry.slotId, out PartInfo part)) count++;
                else
                {
                    known++;
                    if (part != entry.equippedPart) count++;
                }
            }
            return count + equipped.Count - known;
        }

        private void SaveAssemblyState()
        {
            if (selectedEquipment == null) return;

            // equipped 딕셔너리 → assembledParts 배열로 변환
            var entries = new System.Collections.Generic.List<SlotPartEntry>();
            foreach (var kvp in equipped)
            {
                entries.Add(new SlotPartEntry
                {
                    slotId = kvp.Key,
                    equippedPart = kvp.Value
                });
            }
            selectedEquipment.assembledParts = entries.ToArray();
            selectedEquipment.assembledCore = selectedCore;

            EditorUtility.SetDirty(selectedEquipment);
            SaveIfCustomExtension(selectedEquipment);
            AssetDatabase.SaveAssets();

            asmSnapshot = JsonUtility.ToJson(selectedEquipment);

            string name = !string.IsNullOrEmpty(selectedEquipment.equipmentInfo.displayName)
                ? selectedEquipment.equipmentInfo.displayName : selectedEquipment.name;
            AddLog($"{name} 저장함 · 파츠 {entries.Count}개");
        }

        private void RevertAssemblyState()
        {
            if (selectedEquipment == null) return;

            // 스냅샷 기반 복원 (확장자 무관)
            if (!string.IsNullOrEmpty(asmSnapshot))
            {
                JsonUtility.FromJsonOverwrite(asmSnapshot, selectedEquipment);
            }
            else if (IsCustomExtensionAsset(selectedEquipment))
            {
                string assetPath = AssetDatabase.GetAssetPath(selectedEquipment);
                string absPath = UnityPathToAbsolute(assetPath);
                if (absPath != null && System.IO.File.Exists(absPath))
                {
                    string json = System.IO.File.ReadAllText(absPath);
                    JsonUtility.FromJsonOverwrite(json, selectedEquipment);
                }
            }

            // assembledParts → equipped 딕셔너리로 복원
            LoadAssemblyState();

            string name = !string.IsNullOrEmpty(selectedEquipment.equipmentInfo.displayName)
                ? selectedEquipment.equipmentInfo.displayName : selectedEquipment.name;
            AddLog($"{name} 되돌림");
            RebuildAssemblyPreview();
        }

        private void LoadAssemblyState()
        {
            equipped.Clear();
            selectedSlotId = null;
            needRecompute = true;

            if (selectedEquipment == null) return;

            selectedCore = selectedEquipment.assembledCore;

            // assembledParts → equipped 딕셔너리 복원
            if (selectedEquipment.assembledParts != null)
            {
                for (int i = 0; i < selectedEquipment.assembledParts.Length; i++)
                {
                    var entry = selectedEquipment.assembledParts[i];
                    if (!string.IsNullOrEmpty(entry.slotId) && entry.equippedPart != null)
                    {
                        equipped[entry.slotId] = entry.equippedPart;
                    }
                }
            }
        }

        // ══════════════════════════════════════════════════
        // ── PreviewRenderUtility 초기화 / 정리
        // ══════════════════════════════════════════════════

        private void ClearPreviewInstances()
        {
            equippedPartTransforms.Clear();
            viewport.ClearInstances();
        }

        private GameObject InstantiateInPreview(GameObject source)
        {
            return viewport.Instantiate(source);
        }

        // ══════════════════════════════════════════════════
        // ── 프리뷰 인스턴스 구축
        // ══════════════════════════════════════════════════

        /// <summary>
        /// 조립 탭: 코어 + 장착 파츠 전체 구축
        /// </summary>
        private void RebuildAssemblyPreview(bool autoFrame = true)
        {
            ClearPreviewInstances();
            if (viewport.Preview == null || selectedCore == null) return;

            var coreVisual = selectedCore.contribution != null
                ? selectedCore.contribution.visualPrefab : null;

            if (coreVisual == null) return;

            var coreGo = InstantiateInPreview(coreVisual.gameObject);
            coreGo.transform.position = Vector3.zero;
            coreGo.transform.rotation = Quaternion.identity;

            // 2D 판별
            viewport.is2D = coreGo.GetComponentInChildren<SpriteRenderer>() != null;

            // 장착된 파츠들 재귀 배치
            if (selectedCore.childSlots != null)
            {
                for (int i = 0; i < selectedCore.childSlots.Length; i++)
                {
                    PlaceEquippedPartRecursive(coreGo.transform, selectedCore.childSlots[i], i);
                }
            }

            // 카메라 자동 프레이밍 (초기 로드만)
            if (autoFrame) AutoFramePreview();
        }

        /// <summary>
        /// 워크숍 탭: 단일 파츠 구축
        /// </summary>
        private void RebuildWorkshopPreview()
        {
            ClearPreviewInstances();
            if (viewport.Preview == null || mainEquipment == null) return;

            var visual = mainEquipment.contribution != null
                ? mainEquipment.contribution.visualPrefab : null;

            if (visual == null) return;

            var go = InstantiateInPreview(visual.gameObject);
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;

            viewport.is2D = go.GetComponentInChildren<SpriteRenderer>() != null;
            AutoFramePreview();
        }

        /// <summary>Transform 기반 진입점 (루트 호출용)</summary>
        private void PlaceEquippedPartRecursive(Transform parentTransform, PartSlot slot, int index, string parentKey = "")
        {
            if (parentTransform == null) return;
            PlaceEquippedPartRecursive(parentTransform.position, parentTransform.rotation, slot, index, parentKey);
        }

        /// <summary>
        /// 조립 공식: 부모위치 + 부모회전*slot.localPos + 슬롯회전*visualOffset
        /// 자식 슬롯은 파츠 최종 위치/회전(visualOffset 포함) 기준
        /// </summary>
        private void PlaceEquippedPartRecursive(Vector3 parentPos, Quaternion parentRot, PartSlot slot, int index, string parentKey = "")
        {
            string slotKey = GetSlotKey(slot, index, parentKey);
            PartInfo ep = null;
            if (!equipped.TryGetValue(slotKey, out ep)) return;

            var partVisual = ep.contribution != null ? ep.contribution.visualPrefab : null;
            if (partVisual == null) return;

            // 슬롯 회전
            Quaternion slotRot = parentRot * Quaternion.Euler(slot.localRotation);

            // 비주얼 오프셋
            Vector3 visualOffset = ep.contribution != null ? ep.contribution.visualOffset : Vector3.zero;
            Vector3 visualRotOffset = ep.contribution != null ? ep.contribution.visualRotationOffset : Vector3.zero;

            // 최종 회전 먼저 계산 (오프셋 방향 기준)
            Quaternion finalRot = slotRot * Quaternion.Euler(-visualRotOffset);

            // 최종 위치: 부모위치 + 부모회전*슬롯위치 - 파츠회전*파츠오프셋
            Vector3 finalPos = parentPos + parentRot * slot.localPosition - finalRot * visualOffset;

            var partGo = InstantiateInPreview(partVisual.gameObject);
            partGo.transform.position = finalPos;
            partGo.transform.rotation = finalRot;
            viewport.Instances.Add(partGo);
            equippedPartTransforms[slotKey] = partGo.transform;

            // 하위 슬롯은 파츠 최종 위치/회전 기준 재귀
            if (ep.childSlots != null)
            {
                for (int i = 0; i < ep.childSlots.Length; i++)
                    PlaceEquippedPartRecursive(finalPos, finalRot, ep.childSlots[i], i, slotKey);
            }
        }

        private Vector3 GetSlotWorldPosition(Transform parent, PartSlot slot)
        {
            return parent.position + parent.rotation * slot.localPosition;
        }

        private Quaternion GetSlotWorldRotation(Transform parent, PartSlot slot)
        {
            return parent.rotation * Quaternion.Euler(slot.localRotation);
        }

        private void AutoFramePreview()
        {
            viewport.AutoFrame();
        }

        private void CaptureViewportAsIcon(Rect rect)
        {
            if (viewport.Preview == null || mainEquipment == null) return;

            // 마커 없이 캡처
            Texture2D captured = viewport.CaptureStaticPreview(rect);
            if (captured == null)
            {
                AddLog("아이콘을 만들지 못했습니다");
                return;
            }

            // 64x64 리사이즈
            RenderTexture prev = RenderTexture.active;
            RenderTexture scaled = RenderTexture.GetTemporary(64, 64);
            Graphics.Blit(captured, scaled);
            RenderTexture.active = scaled;
            Texture2D icon64 = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            icon64.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            icon64.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(scaled);
            DestroyImmediate(captured);

            // PNG 저장 (경로 포워드슬래시 통일)
            string folder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(mainEquipment));
            if (string.IsNullOrEmpty(folder)) folder = "Assets";
            folder = folder.Replace('\\', '/');
            string fileName = mainEquipment.name + "_icon.png";
            string path = folder + "/" + fileName;
            byte[] pngBytes = icon64.EncodeToPNG();
            System.IO.File.WriteAllBytes(path, pngBytes);
            DestroyImmediate(icon64);

            // 1차 임포트
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            // Sprite 타입으로 변경
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 64;
                importer.maxTextureSize = 64;
                importer.SaveAndReimport();
            }
            else
            {
                AddLog($"아이콘 그림을 읽지 못했습니다: {path}");
                return;
            }

            // Sprite 할당
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (asset is Sprite sp) { sprite = sp; break; }
            }

            if (sprite != null)
            {
                EditPart(part => part.icon = sprite);
                AssetDatabase.SaveAssets();
                AddLog($"{fileName}을 만들어 아이콘에 넣었습니다");
            }
            else
            {
                AddLog($"아이콘 그림을 읽지 못했습니다: {path}");
            }
        }

        // ── 하이어라키 트리 (재귀) ──

        /// <summary>슬롯 표시 이름 생성. slotId → 태그 → 인덱스 폴백</summary>
        private string GetSlotDisplayLabel(PartSlot slot, int index)
        {
            if (!string.IsNullOrEmpty(slot.slotId))
                return slot.slotId;
            if (slot.acceptedTags != null && slot.acceptedTags.Length > 0)
                return string.Join("/", slot.acceptedTags);
            return $"Slot #{index}";
        }

        /// <summary>슬롯 고유 키. 내부 식별용 (equipped, selectedSlotId).
        /// parentKey를 포함하면 경로 기반 키 생성 (깊이 2+ 충돌 방지)</summary>
        private string GetSlotKey(PartSlot slot, int index, string parentKey = "")
        {
            string localKey = !string.IsNullOrEmpty(slot.slotId)
                ? slot.slotId
                : $"__idx_{index}";
            return string.IsNullOrEmpty(parentKey) ? localKey : $"{parentKey}.{localKey}";
        }

        // ================================================================
        // 조립 로직
        // ================================================================

        private void SelectEquipmentProject(EquipmentInfo equipment)
        {
            // 전환 확인
            if (asmIsDirty && selectedEquipment != null && selectedEquipment != equipment)
            {
                string curName = !string.IsNullOrEmpty(selectedEquipment.equipmentInfo.displayName)
                    ? selectedEquipment.equipmentInfo.displayName : selectedEquipment.name;

                int result = EditorUtility.DisplayDialogComplex(
                    "변경사항 저장",
                    $"{curName}에 저장되지 않은 조립 변경사항이 있습니다.",
                    "저장", "저장 안 함", "취소");

                if (result == 0) SaveAssemblyState();
                else if (result == 1) RevertAssemblyState();
                else return;
            }

            selectedEquipment = equipment;
            selectedCore = null;
            equipped.Clear();
            selectedSlotId = null;

            treeCollapsed.Clear();
            needRecompute = true;
            ClearPreviewInstances();

            // 저장된 조립 상태 복원
            LoadAssemblyState();

            // 스냅샷
            asmSnapshot = equipment != null ? JsonUtility.ToJson(equipment) : null;

            string name = !string.IsNullOrEmpty(equipment.equipmentInfo.displayName)
                ? equipment.equipmentInfo.displayName : equipment.name;
            AddLog($"{name} 열림");

            if (selectedCore != null)
                RebuildAssemblyPreview();
        }

        /// <summary>
        /// .equipment 확장자 파일인지 확인
        /// </summary>
        private bool IsEquipmentExtension(EquipmentInfo info)
        {
            if (info == null) return false;
            string path = AssetDatabase.GetAssetPath(info);
            if (string.IsNullOrEmpty(path)) return false;
            return System.IO.Path.GetExtension(path).ToLower() == ".equipment";
        }

        /// <summary>
        /// .part 확장자 파일인지 확인
        /// </summary>
        private bool IsPartExtension(PartInfo info)
        {
            if (info == null) return false;
            string path = AssetDatabase.GetAssetPath(info);
            if (string.IsNullOrEmpty(path)) return false;
            return System.IO.Path.GetExtension(path).ToLower() == ".part";
        }

        private void SelectCore(PartInfo core)
        {
            selectedCore = core;
            equipped.Clear();
            selectedSlotId = null;

            treeCollapsed.Clear();
            needRecompute = true;

            string name = core.name;
            AddLog($"코어: {name}");
            RebuildAssemblyPreview();
        }

        private bool IsCoreAsset(PartInfo info)
        {
            if (info == null || info.partTags == null) return false;
            for (int i = 0; i < info.partTags.Length; i++)
                if (info.partTags[i] == PartTagPresets.Frame) return true;
            return false;
        }

        private void EquipPart(string slotId, PartInfo part)
        {
            if (part == null || selectedCore == null) return;

            PartSlot slot;
            if (!FindSlotInTree(selectedCore, slotId, out slot)) return;

            // 태그 호환성
            if (!AssemblyAssembler.IsCompatible(slot, part))
            {
                AddLog($"{slotId} 자리에는 맞지 않는 파츠입니다");
                return;
            }

            equipped[slotId] = part;
            needRecompute = true;

            AddLog($"{slotId}에 {part.name} 달았습니다");
            RebuildAssemblyPreview(false);
        }

        private void RemovePart(string slotId)
        {
            if (!equipped.ContainsKey(slotId)) return;

            string partName = "";
            var removed = equipped[slotId];
            if (removed != null)
            {
                partName = removed.name;

                // 하위 슬롯의 장착도 제거
                if (removed.childSlots != null)
                {
                    for (int i = 0; i < removed.childSlots.Length; i++)
                        RemovePartRecursive(GetSlotKey(removed.childSlots[i], i, slotId));
                }
            }

            equipped.Remove(slotId);
            needRecompute = true;
            if (selectedSlotId == slotId) selectedSlotId = null;
            AddLog($"{partName} 뺐습니다");
            RebuildAssemblyPreview(false);
        }

        private void RemovePartRecursive(string key)
        {
            if (string.IsNullOrEmpty(key) || !equipped.ContainsKey(key)) return;
            var ep = equipped[key];
            if (ep != null && ep.childSlots != null)
            {
                for (int i = 0; i < ep.childSlots.Length; i++)
                    RemovePartRecursive(GetSlotKey(ep.childSlots[i], i, key));
            }
            equipped.Remove(key);
        }

        private bool FindSlotInTree(PartInfo root, string targetKey, out PartSlot result, string parentKey = "")
        {
            result = default;
            if (root == null || root.childSlots == null) return false;

            for (int i = 0; i < root.childSlots.Length; i++)
            {
                string key = GetSlotKey(root.childSlots[i], i, parentKey);
                if (key == targetKey)
                {
                    result = root.childSlots[i];
                    return true;
                }

                PartInfo child;
                if (equipped.TryGetValue(key, out child) && child != null)
                {
                    if (FindSlotInTree(child, targetKey, out result, key))
                        return true;
                }
            }
            return false;
        }

        private void SelectWorkshopPart(PartInfo part)
        {
            // 전환 확인
            if (wsIsDirty && mainEquipment != null && mainEquipment != part)
            {
                int result = EditorUtility.DisplayDialogComplex(
                    "변경사항 저장",
                    $"{mainEquipment.name}에 저장되지 않은 변경사항이 있습니다.",
                    "저장", "저장 안 함", "취소");

                if (result == 0) SaveWorkshop();
                else if (result == 1) RevertWorkshop();
                else return;
            }

            OpenWorkshopPart(part);
            AddLog(part != null ? part.name + " 열림" : "");
        }

        private void OpenWorkshopPart(PartInfo part)
        {
            mainEquipment = wsShown = part;
            mainSerializedObj = part != null ? new SerializedObject(part) : null;
            wsSelectedSlotIdx = -1;
            GUI.FocusControl(null);
            TakeWorkshopSnapshot();
            if (currentTab == MainTab.Workshop) RebuildWorkshopPreview();
        }

        private void TakeWorkshopSnapshot()
        {
            wsSnapshot = mainEquipment != null ? JsonUtility.ToJson(mainEquipment) : null;
            RebuildSavedPart();
        }

        private void RebuildSavedPart()
        {
            if (wsSaved != null) DestroyImmediate(wsSaved);
            wsSaved = null;
            wsSavedObj = null;
            if (mainEquipment != null && !string.IsNullOrEmpty(wsSnapshot))
            {
                wsSaved = CreateInstance<PartInfo>();
                wsSaved.hideFlags = HideFlags.HideAndDontSave;
                JsonUtility.FromJsonOverwrite(wsSnapshot, wsSaved);
                wsSavedObj = new SerializedObject(wsSaved);
            }
            CountWorkshopChanges();
        }

        private void CountWorkshopChanges()
        {
            wsChanges.Clear();
            if (mainEquipment == null || wsSavedObj == null) return;
            if (mainSerializedObj == null || mainSerializedObj.targetObject != mainEquipment)
                mainSerializedObj = new SerializedObject(mainEquipment);
            mainSerializedObj.Update();
            EquipmentPropertyRows.CollectChanges(mainSerializedObj, wsSavedObj, wsChanges);
        }

        /// <summary>값 줄로 고칠 수 없는 것(태그, 자리 더하기·빼기)을 고친다.</summary>
        private void EditPart(System.Action<PartInfo> edit)
        {
            if (mainEquipment == null) return;
            mainSerializedObj?.ApplyModifiedProperties();
            Undo.RecordObject(mainEquipment, "파츠 편집");
            edit(mainEquipment);
            MarkWorkshopDirty();
        }

        private void MarkWorkshopDirty()
        {
            if (mainEquipment == null) return;
            EditorUtility.SetDirty(mainEquipment);
            CountWorkshopChanges();
        }

        private void SaveWorkshop()
        {
            if (mainEquipment == null) return;
            if (mainSerializedObj != null)
                mainSerializedObj.ApplyModifiedProperties();
            EditorUtility.SetDirty(mainEquipment);
            SaveIfCustomExtension(mainEquipment);
            AssetDatabase.SaveAssets();
            TakeWorkshopSnapshot();
            AddLog($"{mainEquipment.name} 저장함");
        }

        private void RevertWorkshop()
        {
            if (mainEquipment == null || string.IsNullOrEmpty(wsSnapshot)) return;
            JsonUtility.FromJsonOverwrite(wsSnapshot, mainEquipment);
            EditorUtility.SetDirty(mainEquipment);
            CountWorkshopChanges();
            AddLog($"{mainEquipment.name} 되돌림");
            RebuildWorkshopPreview();
        }

        private void ShowTagDropdownMenu(string[] currentTags, System.Action<string[]> onChanged)
        {
            var menu = new GenericMenu();
            var selectedSet = new HashSet<string>(currentTags);

            // Frame(Core) — 최상단 단독 표시
            if (selectedSet.Contains(PartTagPresets.Frame))
            {
                menu.AddDisabledItem(new GUIContent("Frame(Core) ✓"));
            }
            else
            {
                menu.AddItem(new GUIContent("Frame(Core)"), false, () =>
                {
                    var list = new List<string>(currentTags);
                    list.Add(PartTagPresets.Frame);
                    onChanged(list.ToArray());
                });
            }

            menu.AddSeparator("");

            // 카테고리별 태그
            var categories = PartTagPresets.Categories;
            for (int c = 0; c < categories.Length; c++)
            {
                var cat = categories[c];
                for (int t = 0; t < cat.tags.Length; t++)
                {
                    string tag = cat.tags[t];
                    if (selectedSet.Contains(tag))
                    {
                        menu.AddDisabledItem(new GUIContent($"{cat.categoryName}/{tag} ✓"));
                    }
                    else
                    {
                        string capturedTag = tag;
                        menu.AddItem(new GUIContent($"{cat.categoryName}/{tag}"), false, () =>
                        {
                            var list = new List<string>(currentTags);
                            list.Add(capturedTag);
                            onChanged(list.ToArray());
                        });
                    }
                }
            }

            menu.AddSeparator("");
            menu.AddItem(new GUIContent("커스텀 태그 입력..."), false, () =>
            {
                string input = EditorInputDialog.Show("커스텀 태그", "태그 이름:", "");
                if (!string.IsNullOrWhiteSpace(input))
                {
                    string newTag = input.Trim().ToLower().Replace(" ", "_");
                    if (!selectedSet.Contains(newTag))
                    {
                        var list = new List<string>(currentTags);
                        list.Add(newTag);
                        onChanged(list.ToArray());
                    }
                }
            });

            menu.ShowAsContext();
        }

        private void ShowSingleTagMenu(string currentTag, System.Action<string> onChanged)
        {
            var menu = new GenericMenu();

            // 없음 옵션
            menu.AddItem(new GUIContent("(없음)"), string.IsNullOrEmpty(currentTag), () =>
            {
                onChanged(null);
            });

            menu.AddSeparator("");

            // Frame(Core)
            bool isFrame = currentTag == PartTagPresets.Frame;
            menu.AddItem(new GUIContent("Frame(Core)"), isFrame, () =>
            {
                onChanged(PartTagPresets.Frame);
            });

            menu.AddSeparator("");

            // 카테고리별
            var categories = PartTagPresets.Categories;
            for (int c = 0; c < categories.Length; c++)
            {
                var cat = categories[c];
                for (int t = 0; t < cat.tags.Length; t++)
                {
                    string tag = cat.tags[t];
                    string capturedTag = tag;
                    bool selected = tag == currentTag;
                    menu.AddItem(new GUIContent($"{cat.categoryName}/{tag}"), selected, () =>
                    {
                        onChanged(capturedTag);
                    });
                }
            }

            menu.ShowAsContext();
        }

        // ================================================================
        // 스탯 합산
        // ================================================================

        private void RecomputeStats()
        {
            if (selectedEquipment == null || selectedCore == null) return;

            PartData[] tempParts = BuildTempPartsFromCore();
            partModifiers = EquipmentAssembler.CollectPartModifiers(tempParts);
        }

        private PartData[] BuildTempPartsFromCore()
        {
            if (selectedCore == null || selectedCore.childSlots == null) return null;

            var parts = new PartData[selectedCore.childSlots.Length];
            for (int i = 0; i < selectedCore.childSlots.Length; i++)
            {
                string key = GetSlotKey(selectedCore.childSlots[i], i);
                PartInfo ep;
                if (equipped.TryGetValue(key, out ep) && ep != null)
                    parts[i] = new PartData(ep, i);
            }
            return parts;
        }

        // 프리팹 피커에서 GameObject 선택 → Renderer 추출하여 할당
        private void HandleVisualPrefabPicker()
        {
            if (Event.current.commandName == "ObjectSelectorUpdated"
                && EditorGUIUtility.GetObjectPickerControlID() == visualPrefabPickerControlId)
            {
                var pickedGo = EditorGUIUtility.GetObjectPickerObject() as GameObject;
                if (pickedGo == null) return;

                var r = pickedGo.GetComponent<Renderer>();
                if (r == null)
                {
                    Debug.LogWarning($"'{pickedGo.name}'에 Renderer 컴포넌트가 없습니다.");
                    return;
                }

                SetVisualPrefab(r);
                Repaint();
            }

            if (Event.current.commandName == "ObjectSelectorClosed"
                && EditorGUIUtility.GetObjectPickerControlID() == visualPrefabPickerControlId)
            {
                var pickedGo = EditorGUIUtility.GetObjectPickerObject() as GameObject;
                if (pickedGo == null) SetVisualPrefab(null);
                Repaint();
            }
        }

        private void SetVisualPrefab(Renderer prefab)
        {
            if (mainEquipment == null || mainEquipment.contribution == null) return;
            EditPart(part => part.contribution.visualPrefab = prefab);
            RebuildWorkshopPreview();
        }

        private bool IsPartAsset(PartInfo info)
        {
            if (info == null) return false;
            return info.partTags != null && info.partTags.Length > 0;
        }

        // ================================================================
        // CRUD
        // ================================================================

        private void CreateNewEquipmentInfo()
        {
            string defaultFolder = GetSaveFolderAbsolute();
            string absolutePath = EditorUtility.SaveFilePanel(
                "새 장비 생성", defaultFolder, "New_EquipmentInfo", "equipment");
            if (string.IsNullOrEmpty(absolutePath)) return;

            string relativePath = AbsoluteToUnityPath(absolutePath);
            if (relativePath == null)
            {
                EditorUtility.DisplayDialog("오류", "Assets/ 또는 Packages/ 내부 경로만 가능합니다.", "확인");
                return;
            }

            if (!CanWriteCommonAsset(relativePath)) return;
            var newAsset = ScriptableObject.CreateInstance<EquipmentInfo>();
            newAsset.equipmentInfo.id = System.IO.Path.GetFileNameWithoutExtension(absolutePath);
            newAsset.equipmentInfo.displayName = newAsset.equipmentInfo.id;

            SaveEquipmentToFile(absolutePath, newAsset);
            DestroyImmediate(newAsset);
            AssetDatabase.Refresh();

            var imported = AssetDatabase.LoadAssetAtPath<EquipmentInfo>(relativePath);
            if (imported != null)
            {
                RefreshDataList();
                SelectEquipmentProject(imported);
                Selection.activeObject = imported;
                AddLog($"새 장비 생성: {imported.equipmentInfo.id}");
            }
            GUIUtility.ExitGUI();
        }

        private void DuplicateEquipmentInfo()
        {
            // Assembly 탭: EquipmentInfo 복제
            if (currentTab != MainTab.Assembly || selectedEquipment == null) return;

            string srcPath = AssetDatabase.GetAssetPath(selectedEquipment);
            string folder = System.IO.Path.GetDirectoryName(srcPath).Replace("\\", "/");
            string srcName = System.IO.Path.GetFileNameWithoutExtension(srcPath);
            string ext = System.IO.Path.GetExtension(srcPath);

            if (ext == ".asset") ext = ".equipment";

            string newPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{srcName}_copy{ext}");
            string absNewPath = UnityPathToAbsolute(newPath);

            SaveEquipmentToFile(absNewPath, selectedEquipment);
            AssetDatabase.Refresh();

            var newAsset = AssetDatabase.LoadAssetAtPath<EquipmentInfo>(newPath);
            if (newAsset != null)
            {
                RefreshDataList();
                SelectEquipmentProject(newAsset);
                Selection.activeObject = newAsset;
                AddLog($"복제: {srcName}");
            }
            GUIUtility.ExitGUI();
        }

        private void DeleteEquipmentInfo()
        {
            if (currentTab == MainTab.Assembly)
            {
                if (selectedEquipment == null) return;
                string path = AssetDatabase.GetAssetPath(selectedEquipment);
                string name = !string.IsNullOrEmpty(selectedEquipment.equipmentInfo.displayName)
                    ? selectedEquipment.equipmentInfo.displayName : selectedEquipment.name;

                if (!EditorUtility.DisplayDialog("삭제",
                    $"'{name}'을(를) 삭제하시겠습니까?\n{path}", "삭제", "취소"))
                    return;

                AddLog($"삭제: {name}");
                selectedEquipment = null;
                selectedCore = null;
                equipped.Clear();
                AssetDatabase.DeleteAsset(path);
            }
            else
            {
                if (mainEquipment == null) return;
                string path = AssetDatabase.GetAssetPath(mainEquipment);
                string name = mainEquipment.name;

                if (!EditorUtility.DisplayDialog("삭제",
                    $"'{name}'을(를) 삭제하시겠습니까?\n{path}", "삭제", "취소"))
                    return;

                AddLog($"삭제: {name}");
                mainEquipment = null;
                mainSerializedObj = null;
                AssetDatabase.DeleteAsset(path);
            }

            AssetDatabase.SaveAssets();
            RefreshDataList();
            GUIUtility.ExitGUI();
        }

        private void EnsurePartsFolderExists()
        {
            if (AssetDatabase.IsValidFolder(PARTS_SAVE_FOLDER)) return;
            string[] segments = PARTS_SAVE_FOLDER.Split('/');
            string current = segments[0];
            for (int i = 1; i < segments.Length; i++)
            {
                string next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, segments[i]);
                current = next;
            }
        }

        private void CreatePartInfo()
        {
            EnsurePartsFolderExists();
            string absoluteFolder = UnityPathToAbsolute(PARTS_SAVE_FOLDER);
            if (absoluteFolder == null) absoluteFolder = Application.dataPath + "/Data/EQ/Parts";

            string absolutePath = EditorUtility.SaveFilePanel(
                "새 파츠 생성", absoluteFolder, "New_Part", "part");
            if (string.IsNullOrEmpty(absolutePath)) return;

            string relativePath = AbsoluteToUnityPath(absolutePath);
            if (relativePath == null)
            {
                EditorUtility.DisplayDialog("오류", "Assets/ 또는 Packages/ 내부 경로만 가능합니다.", "확인");
                return;
            }

            if (!CanWriteCommonAsset(relativePath)) return;
            var newAsset = ScriptableObject.CreateInstance<PartInfo>();
            newAsset.contribution = new PartContribution();

            // 조립탭에서 슬롯 선택 중이면 해당 슬롯의 acceptedTags를 자동 할당
            if (currentTab == MainTab.Assembly && !string.IsNullOrEmpty(selectedSlotId) && selectedCore != null)
            {
                PartSlot sel;
                if (FindSlotInTree(selectedCore, selectedSlotId, out sel)
                    && sel.acceptedTags != null && sel.acceptedTags.Length > 0)
                {
                    newAsset.partTags = (string[])sel.acceptedTags.Clone();
                }
                else
                {
                    newAsset.partTags = new string[0];
                }
            }
            else
            {
                newAsset.partTags = new string[0];
            }

            SaveEquipmentToFile(absolutePath, newAsset);
            DestroyImmediate(newAsset);
            AssetDatabase.Refresh();

            var imported = AssetDatabase.LoadAssetAtPath<PartInfo>(relativePath);
            if (imported != null)
            {
                RefreshDataList();
                SelectWorkshopPart(imported);
                Selection.activeObject = imported;
                SetTab(MainTab.Workshop);
                AddLog($"새 파츠 생성: {imported.name}");
            }
            GUIUtility.ExitGUI();
        }

        private void DuplicatePartInfo()
        {
            if (mainEquipment == null) return;

            string srcPath = AssetDatabase.GetAssetPath(mainEquipment);
            string srcName = System.IO.Path.GetFileNameWithoutExtension(srcPath);

            EnsurePartsFolderExists();
            string newPath = AssetDatabase.GenerateUniqueAssetPath(
                $"{PARTS_SAVE_FOLDER}/{srcName}_copy.part");
            string absNewPath = UnityPathToAbsolute(newPath);

            SaveEquipmentToFile(absNewPath, mainEquipment);
            AssetDatabase.Refresh();

            var newAsset = AssetDatabase.LoadAssetAtPath<PartInfo>(newPath);
            if (newAsset != null)
            {
                RefreshDataList();
                SelectWorkshopPart(newAsset);
                Selection.activeObject = newAsset;
                AddLog($"파츠 복제: {srcName}");
            }
            GUIUtility.ExitGUI();
        }

        private void DeletePartInfo()
        {
            if (mainEquipment == null) return;

            string path = AssetDatabase.GetAssetPath(mainEquipment);
            string name = mainEquipment.name;
            if (string.IsNullOrEmpty(name)) name = mainEquipment.name;

            if (!EditorUtility.DisplayDialog("파츠 삭제",
                $"'{name}'을(를) 삭제하시겠습니까?\n{path}", "삭제", "취소"))
                return;

            AddLog($"파츠 삭제: {name}");
            mainEquipment = null;
            mainSerializedObj = null;

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.SaveAssets();
            RefreshDataList();
            GUIUtility.ExitGUI();
        }

        private void ExportToJson()
        {
            ScriptableObject target = currentTab == MainTab.Assembly
                ? (ScriptableObject)selectedEquipment : mainEquipment;
            if (target == null) return;

            string json = EquipmentGuidSerializer.ToJson(target);
            string defaultName = target.name;

            string savePath = EditorUtility.SaveFilePanel("JSON 내보내기", "", defaultName, "json");
            if (string.IsNullOrEmpty(savePath)) return;
            if (!CanWriteCommonAsset(AbsoluteToUnityPath(savePath))) return;

            System.IO.File.WriteAllText(savePath, json, System.Text.Encoding.UTF8);
            AddLog($"JSON 내보내기: {defaultName}");
        }

        private void ImportFromJson()
        {
            string loadPath = EditorUtility.OpenFilePanel("JSON 가져오기", "", "json");
            if (string.IsNullOrEmpty(loadPath)) return;

            string json = System.IO.File.ReadAllText(loadPath, System.Text.Encoding.UTF8);
            string defaultFolder = GetSaveFolderAbsolute();
            string fileName = System.IO.Path.GetFileNameWithoutExtension(loadPath);
            string savePath = EditorUtility.SaveFilePanel(
                "가져온 장비 저장 위치", defaultFolder, fileName, "asset");
            if (string.IsNullOrEmpty(savePath)) return;

            string relativePath = AbsoluteToUnityPath(savePath);
            if (relativePath == null)
            {
                EditorUtility.DisplayDialog("오류", "Assets/ 또는 Packages/ 내부 경로만 가능합니다.", "확인");
                return;
            }

            if (!CanWriteCommonAsset(relativePath)) return;
            var newAsset = ScriptableObject.CreateInstance<PartInfo>();
            EquipmentGuidSerializer.FromJsonOverwrite(json, newAsset);

            AssetDatabase.CreateAsset(newAsset, relativePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            RefreshDataList();
            SelectWorkshopPart(newAsset);
            Selection.activeObject = newAsset;
            AddLog($"JSON 가져오기: {fileName}");
        }

        private void RenameEquipmentInfo()
        {
            if (mainEquipment == null) return;

            string oldPath = AssetDatabase.GetAssetPath(mainEquipment);
            string oldName = System.IO.Path.GetFileNameWithoutExtension(oldPath);
            string ext = System.IO.Path.GetExtension(oldPath);
            string folder = System.IO.Path.GetDirectoryName(oldPath).Replace("\\", "/");

            string newName = EditorInputDialog.Show("이름 변경", "새 파일 이름:", oldName);
            if (string.IsNullOrEmpty(newName) || newName == oldName) return;

            // 중복 체크
            string newPath = $"{folder}/{newName}{ext}";
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(newPath) != null)
            {
                EditorUtility.DisplayDialog("이름 변경 실패",
                    $"'{newName}{ext}' 파일이 이미 존재합니다.\n다른 이름을 사용하세요.", "확인");
                return;
            }

            string result = AssetDatabase.RenameAsset(oldPath, newName);
            if (!string.IsNullOrEmpty(result))
            {
                Debug.LogError($"[장비 에디터] 이름 변경 실패: {result}");
                return;
            }

            AssetDatabase.SaveAssets();
            RefreshDataList();
            Repaint();
            AddLog($"이름 변경: {oldName} -> {newName}");
        }

        // ================================================================
        // 커스텀 확장자 저장/로드 유틸
        // ================================================================

        /// <summary>
        /// ScriptableObject를 JSON으로 직렬화하여 파일에 저장한다.
        /// </summary>
        private void SaveEquipmentToFile(string absolutePath, ScriptableObject info)
        {
            string json = EquipmentGuidSerializer.ToJson(info);
            string dir = System.IO.Path.GetDirectoryName(absolutePath);
            if (!System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(absolutePath, json, System.Text.Encoding.UTF8);
        }

        /// <summary>
        /// 커스텀 확장자(.equipment/.part) 파일이면 JSON을 다시 써서 동기화한다.
        /// .asset 파일이면 Unity가 자동 관리하므로 아무것도 안 한다.
        /// </summary>
        private void SaveIfCustomExtension(ScriptableObject info)
        {
            if (info == null) return;
            string assetPath = AssetDatabase.GetAssetPath(info);
            if (string.IsNullOrEmpty(assetPath)) return;

            string ext = System.IO.Path.GetExtension(assetPath).ToLower();
            if (ext != ".equipment" && ext != ".part") return;

            string absPath = UnityPathToAbsolute(assetPath);
            if (absPath == null) return;

            SaveEquipmentToFile(absPath, info);
            AssetDatabase.ImportAsset(assetPath);
        }

        /// <summary>
        /// 커스텀 확장자 파일인지 확인한다.
        /// </summary>
        private bool IsCustomExtensionAsset(ScriptableObject info)
        {
            if (info == null) return false;
            string path = AssetDatabase.GetAssetPath(info);
            if (string.IsNullOrEmpty(path)) return false;
            string ext = System.IO.Path.GetExtension(path).ToLower();
            return ext == ".equipment" || ext == ".part";
        }

        // ================================================================
        // 경로 유틸
        // ================================================================

        private string GetSaveFolderAbsolute()
        {
            ScriptableObject target = mainEquipment != null ? (ScriptableObject)mainEquipment : selectedEquipment;
            if (target != null)
            {
                string unityPath = AssetDatabase.GetAssetPath(target);

                if (unityPath.StartsWith("Packages/"))
                {
                    var pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(unityPath);
                    if (pkgInfo != null)
                    {
                        string pkgPrefix = "Packages/" + pkgInfo.name;
                        string relativePart = unityPath.Substring(pkgPrefix.Length);
                        string absolute = pkgInfo.resolvedPath.Replace("\\", "/") + relativePart;
                        string dir = System.IO.Path.GetDirectoryName(absolute).Replace("\\", "/");
                        if (System.IO.Directory.Exists(dir)) return dir;
                    }
                }

                string abs = UnityPathToAbsolute(unityPath);
                if (abs != null)
                {
                    string dir2 = System.IO.Path.GetDirectoryName(abs).Replace("\\", "/");
                    if (System.IO.Directory.Exists(dir2)) return dir2;
                }
            }
            return Application.dataPath;
        }

        private string AbsoluteToUnityPath(string absolutePath)
        {
            absolutePath = absolutePath.Replace("\\", "/");
            string dataPath = Application.dataPath.Replace("\\", "/");
            string projectRoot = System.IO.Path.GetDirectoryName(dataPath).Replace("\\", "/");
            string packagesPath = projectRoot + "/Packages";

            if (absolutePath.StartsWith(dataPath))
                return "Assets" + absolutePath.Substring(dataPath.Length);

            if (absolutePath.StartsWith(packagesPath))
                return "Packages" + absolutePath.Substring(packagesPath.Length);

            var allPackages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
            for (int i = 0; i < allPackages.Length; i++)
            {
                string resolved = allPackages[i].resolvedPath.Replace("\\", "/");
                if (absolutePath.StartsWith(resolved))
                    return "Packages/" + allPackages[i].name + absolutePath.Substring(resolved.Length);
            }
            return null;
        }

        private string UnityPathToAbsolute(string unityPath)
        {
            string projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath).Replace("\\", "/");

            if (unityPath.StartsWith("Assets"))
                return projectRoot + "/" + unityPath;

            if (unityPath.StartsWith("Packages/"))
            {
                var pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(unityPath);
                if (pkgInfo != null)
                {
                    string pkgPrefix = "Packages/" + pkgInfo.name;
                    string relativePart = unityPath.Substring(pkgPrefix.Length);
                    return pkgInfo.resolvedPath.Replace("\\", "/") + relativePart;
                }
                return projectRoot + "/" + unityPath;
            }
            return null;
        }
    }
}
