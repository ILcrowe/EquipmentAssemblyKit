using System.Collections.Generic;
using EditorToolKit;
using UnityEditor;
using UnityEngine;

namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    // 공용 탭의 그리기. 왼쪽 목록, 가운데 미리보기와 맞는 파츠 띠, 오른쪽 값 칸이다.
    public partial class EquipmentInfoWindowEditor
    {
        private struct SlotNode
        {
            public string Key;
            public PartSlot Slot;
            public int Index, Depth;
            public PartInfo Part;
            public bool HasChildren, Placed;
            public Vector3 ParentPosition, Position;
            public Quaternion Rotation;
        }

        private static readonly string[] ModeNames = { "완성 조합", "파츠" };
        private static readonly string[] CrudNames = { "새로 만들기", "복제", "지우기" };
        private static readonly string[] SlotActions = { "빼기", "이 파츠 편집", "새 파츠" };
        private static readonly string[] FileActions = { "이름 바꾸기", "프로젝트에서 보기", "JSON 내보내기", "JSON 가져오기", "목록 새로 읽기" };
        private static readonly string[] FileActionsWithoutPart = { "JSON 가져오기", "목록 새로 읽기" };

        private static readonly Dictionary<string, ToolValue> FieldMap = new Dictionary<string, ToolValue>
        {
            ["icon"] = new ToolValue("아이콘", 0f, 0f),
            ["weight"] = new ToolValue("무게", 0f, 20f, 2, "kg"),
            ["visualPrefab"] = new ToolValue("그림 프리팹", 0f, 0f),
            ["visualOffset"] = new ToolValue("붙는 점", -2f, 2f, 3),
            ["visualRotationOffset"] = new ToolValue("그림 각도", -180f, 180f, 1, "°"),
            ["isRequired"] = new ToolValue("꼭 있어야 함", 0f, 1f),
            ["localPosition"] = new ToolValue("위치", -2f, 2f, 3),
            ["localRotation"] = new ToolValue("각도", -180f, 180f, 1, "°"),
            ["connectVisualPrefab"] = new ToolValue("잇는 프리팹", 0f, 0f, tip: "이 자리와 잇는 대상 사이에 그리는 줄(벨트, 슬링)"),
            ["hasDefense"] = new ToolValue("방어를 더함", 0f, 1f),
            ["defenseValue"] = new ToolValue("방어력", 0f, 100f, 0),
            ["hardness"] = new ToolValue("단단함", 0f, 100f, 0),
            ["hasContainer"] = new ToolValue("보관 칸을 더함", 0f, 1f),
            ["containerSlotCount"] = new ToolValue("칸 수", 0f, 50f, 0, "칸"),
            ["containerMaxWeight"] = new ToolValue("담는 무게", 0f, 100f, 1, "kg"),
            ["allowedCategories"] = new ToolValue("담는 종류", 0f, 0f),
            ["jamProbability"] = new ToolValue("걸릴 가능성", -100f, 100f, 0),
            ["variants"] = new ToolValue("다른 모양", 0f, 0f),
            ["sounds"] = new ToolValue("소리", 0f, 0f),
        };

        private EquipmentBrowser asmBrowser, wsBrowser;
        private EquipmentPropertyRows partRows;
        private readonly ToolCardStrip partStrip = new ToolCardStrip();
        private readonly List<ToolCard> cards = new List<ToolCard>();
        private readonly List<SlotNode> nodes = new List<SlotNode>();
        private string stripFilter = "";
        private Vector2 asmBodyScroll, wsBodyScroll;
        private bool showSlotNames = true, rareOpen, fileOpen;

        private void InitializeView()
        {
            asmBrowser = new EquipmentBrowser();
            wsBrowser = new EquipmentBrowser();
            partRows = new EquipmentPropertyRows(property => FieldMap.TryGetValue(property.name, out ToolValue info) ? info : new ToolValue(property.displayName, 0f, 100f));
        }

        private void Later(System.Action action)
        {
            pending = action;
            Repaint();
        }

        private void DrawCommonPage(Rect area)
        {
            var next = (MainTab)frame.Begin(area, ModeNames, (int)currentTab);
            if (next != currentTab) SetTab(next);
            if (currentTab == MainTab.Assembly)
            {
                DrawAssemblyBrowser();
                CollectNodes();
                DrawAssemblyStrip();
                DrawAssemblyView();
                DrawAssemblyBody();
            }
            else
            {
                DrawWorkshopBrowser();
                DrawWorkshopStrip();
                DrawWorkshopView();
                DrawWorkshopBody();
            }
            frame.End();
        }

        private static string NameOf(EquipmentInfo info) => !string.IsNullOrEmpty(info.equipmentInfo.displayName) ? info.equipmentInfo.displayName : info.name;

        private static void CenterNote(Rect rect, string text) =>
            ToolSkin.Label(ToolLayout.Inset(rect, 24f, 8f), text, ToolSkin.Dim, anchor: TextAnchor.MiddleCenter, wrap: true);

        private static void PictureOf(PartInfo part, out Sprite sprite, out Texture texture)
        {
            sprite = null;
            texture = null;
            if (part == null) return;
            sprite = part.icon != null ? part.icon : part.sprite;
            Renderer visual = part.contribution?.visualPrefab;
            if (sprite != null || visual == null) return;
            texture = AssetPreview.GetAssetPreview(visual.gameObject);
            if (texture == null) texture = AssetPreview.GetMiniThumbnail(visual.gameObject);
        }

        private static string TagText(string[] tags) => tags != null && tags.Length > 0 ? string.Join(", ", tags) : "태그 없음";

        private void DrawHint(string guide) =>
            ToolHandles.Hint(frame.View, lastLogMessage.Length > 0 && EditorApplication.timeSinceStartup - lastLogTime < 8.0 ? lastLogMessage : guide);

        private void DrawViewToggles()
        {
            float right = frame.View.xMax - 10f, left = frame.View.x + 10f;
            if (ToolButtons.Toggle(ref right, frame.View.y + 8f, "자리 이름", showSlotNames)) showSlotNames = !showSlotNames;
            if (EquipmentPageFrame.ViewButton(ref left, frame.View.y + 8f, "처음 크기로", "미리보기를 돌리거나 옮긴 것을 되돌립니다")) viewport.AutoFrame();
            if (currentTab == MainTab.Workshop && EquipmentPageFrame.ViewButton(ref left, frame.View.y + 8f, "이 모습을 아이콘으로", "지금 보이는 모습을 64x64 그림으로 저장하고 아이콘에 넣습니다")) CaptureViewportAsIcon(frame.View);
        }

        // ── 완성 조합 ──

        private void DrawAssemblyBrowser()
        {
            int pressed = frame.Actions(CrudNames, selectedEquipment != null ? 7 : 1);
            asmBrowser.Begin();
            bool dirty = asmIsDirty;
            foreach (EquipmentInfo data in dataList)
            {
                if (data == null || !IsEquipmentExtension(data)) continue;
                PartInfo core = data == selectedEquipment ? selectedCore : data.assembledCore;
                PictureOf(core, out Sprite sprite, out Texture texture);
                string coreName = core != null ? core.name : "코어 없음";
                asmBrowser.Add(coreName, new ToolPicture
                {
                    Id = AssetDatabase.GetAssetPath(data), Label = NameOf(data), Picture = sprite, Texture = texture,
                    Edited = dirty && data == selectedEquipment, Tip = $"{NameOf(data)}\nID {data.equipmentInfo.id}\n코어 {coreName}"
                }, data.equipmentInfo.id + " " + data.name);
            }
            string now = selectedEquipment != null ? AssetDatabase.GetAssetPath(selectedEquipment) : null;
            string next = asmBrowser.Draw(frame.Left, now, "장비가 없습니다. 아래 새로 만들기를 누르세요.");
            if (next != now)
            {
                EquipmentInfo picked = dataList.Find(data => data != null && AssetDatabase.GetAssetPath(data) == next);
                if (picked != null) SelectEquipmentProject(picked);
                GUIUtility.ExitGUI();
            }
            switch (pressed)
            {
                case 0: CreateNewEquipmentInfo(); break;
                case 1: DuplicateEquipmentInfo(); break;
                case 2: DeleteEquipmentInfo(); break;
            }
        }

        private void CollectNodes()
        {
            nodes.Clear();
            if (selectedEquipment == null || selectedCore == null) return;
            Transform root = viewport.Instances.Count > 0 && viewport.Instances[0] != null ? viewport.Instances[0].transform : null;
            CollectNodes(selectedCore, root, 0, "");
        }

        private void CollectNodes(PartInfo owner, Transform parent, int depth, string parentKey)
        {
            if (owner.childSlots == null || depth > 12) return;
            for (int i = 0; i < owner.childSlots.Length; i++)
            {
                PartSlot slot = owner.childSlots[i];
                string key = GetSlotKey(slot, i, parentKey);
                equipped.TryGetValue(key, out PartInfo part);
                var node = new SlotNode { Key = key, Slot = slot, Index = i, Depth = depth, Part = part, HasChildren = part != null && part.childSlots != null && part.childSlots.Length > 0, Placed = parent != null };
                if (node.Placed)
                {
                    node.ParentPosition = parent.position;
                    node.Position = GetSlotWorldPosition(parent, slot);
                    node.Rotation = GetSlotWorldRotation(parent, slot);
                }
                nodes.Add(node);
                if (!node.HasChildren) continue;
                CollectNodes(part, equippedPartTransforms.TryGetValue(key, out Transform at) && at != null ? at : parent, depth + 1, key);
            }
        }

        private void DrawAssemblyStrip()
        {
            Rect strip = frame.Strip();
            if (selectedEquipment == null) { CenterNote(strip, "왼쪽에서 장비를 고르세요."); return; }
            Rect head = ToolLayout.CutTop(ref strip, 26f), find = new Rect(head.xMax - 150f, head.y, 150f, head.height);
            strip.yMin += 6f;
            head.xMax = find.x - 8f;
            stripFilter = ToolButtons.Search(find, stripFilter);

            cards.Clear();
            string now = null;
            if (selectedCore == null)
            {
                EquipmentPageFrame.StripTitle(ref head, "바탕이 될 코어를 고르세요");
                foreach (PartInfo part in partDataList)
                    if (part != null && IsCoreAsset(part) && MatchesSearch(part, stripFilter))
                        AddCard(part, $"{part.weight:0.##}kg · 자리 {(part.childSlots != null ? part.childSlots.Length : 0)}", ToolTone.Normal);
                if (cards.Count == 0) { CenterNote(strip, "코어로 쓸 파츠가 없습니다. 파츠에 frame 태그를 달면 여기에 나옵니다."); return; }
            }
            else
            {
                int index = nodes.FindIndex(node => node.Key == selectedSlotId);
                if (index < 0)
                {
                    EquipmentPageFrame.StripTitle(ref head, "자리를 누르면 맞는 파츠가 여기에 나옵니다");
                    CenterNote(strip, "미리보기의 점이나 오른쪽의 자리를 누르세요.");
                    return;
                }
                SlotNode picked = nodes[index];
                int pressed = EquipmentPageFrame.StripTitle(ref head, $"{GetSlotDisplayLabel(picked.Slot, picked.Index)} 자리에 맞는 파츠", SlotActions, picked.Part != null ? 7 : 4);
                if (pressed == 0) { RemovePart(picked.Key); GUIUtility.ExitGUI(); }
                if (pressed == 1) { EditEquippedPart(picked.Part); GUIUtility.ExitGUI(); }
                if (pressed == 2) CreatePartInfo();
                now = picked.Part != null ? AssetDatabase.GetAssetPath(picked.Part) : null;
                foreach (PartInfo part in partDataList)
                {
                    if (part == null || !IsPartAsset(part) || IsCoreAsset(part) || !SharesTag(picked.Slot.acceptedTags, part.partTags) || !MatchesSearch(part, stripFilter)) continue;
                    float gap = part.weight - (picked.Part != null ? picked.Part.weight : 0f);
                    AddCard(part, part == picked.Part ? "지금 단 것" : Mathf.Abs(gap) < .005f ? "무게 같음" : $"{gap:+0.##;-0.##}kg",
                        part == picked.Part || Mathf.Abs(gap) < .005f ? ToolTone.Normal : gap > 0f ? ToolTone.Worse : ToolTone.Better);
                }
                if (cards.Count == 0)
                {
                    CenterNote(strip, string.IsNullOrEmpty(stripFilter) ? $"맞는 파츠가 없습니다. 이 자리는 {TagText(picked.Slot.acceptedTags)} 태그를 받습니다." : "찾는 파츠가 없습니다.");
                    return;
                }
            }
            string next = partStrip.Draw(strip, cards, now);
            if (next == now) return;
            PartInfo chosen = partDataList.Find(part => part != null && AssetDatabase.GetAssetPath(part) == next);
            if (chosen == null) return;
            if (selectedCore == null) SelectCore(chosen); else EquipPart(selectedSlotId, chosen);
            GUIUtility.ExitGUI();
        }

        private void AddCard(PartInfo part, string note, ToolTone tone)
        {
            PictureOf(part, out Sprite sprite, out Texture texture);
            cards.Add(new ToolCard { Id = AssetDatabase.GetAssetPath(part), Label = part.name, Note = note, Tone = tone, Picture = sprite, Texture = texture, Tip = $"{part.name}\n{TagText(part.partTags)}\n{part.weight:0.##}kg" });
        }

        private static bool MatchesSearch(PartInfo part, string filter) =>
            string.IsNullOrEmpty(filter) || part.name.IndexOf(filter, System.StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool SharesTag(string[] accepted, string[] tags)
        {
            if (accepted == null) return true;
            foreach (string tag in accepted)
                if (System.Array.IndexOf(tags, tag) >= 0) return true;
            return false;
        }

        private void EditEquippedPart(PartInfo part)
        {
            SelectWorkshopPart(part);
            if (mainEquipment == part) SetTab(MainTab.Workshop);
        }

        private void DrawAssemblyView()
        {
            bool shown = selectedCore != null && selectedCore.contribution?.visualPrefab != null && viewport.Instances.Count > 0;
            if (!shown)
            {
                EditorGUI.DrawRect(frame.View, ToolSkin.View);
                CenterNote(frame.View, selectedEquipment == null ? "왼쪽에서 장비를 고르세요." : selectedCore == null ? "아래에서 코어를 고르면 조립이 시작됩니다." : "이 코어에 그림 프리팹이 없어 미리보기가 나오지 않습니다. 자리는 오른쪽에서 고를 수 있습니다.");
                return;
            }
            if (Event.current.type != EventType.Repaint) { DrawViewToggles(); DrawSlotPoints(); }
            viewport.RenderViewport(frame.View, DrawAssemblyLines, null);
            if (Event.current.type != EventType.Repaint) return;
            DrawSlotPoints();
            DrawViewToggles();
            DrawHint("점을 누르면 아래에 맞는 파츠가 나옵니다 · 왼쪽 끌기로 돌리고 오른쪽 끌기로 옮깁니다");
        }

        private void DrawSlotPoints()
        {
            foreach (SlotNode node in nodes)
            {
                if (!node.Placed || !viewport.TryProject(frame.View, node.Position, out Vector2 at)) continue;
                string label = GetSlotDisplayLabel(node.Slot, node.Index), tip = $"{label}\n{(node.Part != null ? node.Part.name : node.Slot.isRequired ? "비어 있음 · 꼭 있어야 함" : "비어 있음")}\n받는 태그: {TagText(node.Slot.acceptedTags)}";
                if (ToolHandles.Point(frame.View, ref at, showSlotNames || node.Key == selectedSlotId ? label : null, node.Key == selectedSlotId, false, size: 22f, tip: tip) == ToolHandleResult.Pressed)
                    selectedSlotId = node.Key;
            }
        }

        private void DrawAssemblyLines()
        {
            float scale = EditorViewport.MARKER_RADIUS * viewport.zoom * .15f;
            foreach (SlotNode node in nodes)
            {
                if (!node.Placed) continue;
                bool missing = node.Part == null && node.Slot.isRequired;
                gizmo.DrawConnectionLine(node.ParentPosition, node.Position, missing ? RequiredColor : node.Part != null ? ToolSkin.Better : Color.gray);
                if (missing) gizmo.DrawRequiredRing(node.Position, node.Rotation, scale, RequiredColor);
            }
        }

        private void DrawAssemblyBody()
        {
            ToolPanel.Header(frame.Header, selectedEquipment != null ? NameOf(selectedEquipment) + " · 조립" : "장비");
            float width = ToolPanel.BeginBody(frame.Body, ref asmBodyScroll);
            if (selectedEquipment == null) ToolPanel.Note(width, "장비를 고르면 자리와 합계가 나옵니다.");
            else if (selectedCore == null) ToolPanel.Note(width, $"ID {selectedEquipment.equipmentInfo.id}\n아래 띠에서 코어를 고르면 자리가 나옵니다.");
            else DrawAssemblyValues(width);
            fileOpen = ToolPanel.Fold(width, fileOpen, "목록");
            if (fileOpen && ToolButtons.WrapActions(width, new[] { "장비 찾아 보기", "목록 새로 읽기" }) is var action && action >= 0)
            {
                if (action == 0) { if (selectedEquipment != null) EditorGUIUtility.PingObject(selectedEquipment); }
                else RefreshDataList();
            }
            ToolPanel.EndBody();
            switch (ToolPanel.Save(frame.SaveRow, CountAssemblyChanges()))
            {
                case ToolSaveAction.Save: SaveAssemblyState(); break;
                case ToolSaveAction.RevertAll: RevertAssemblyState(); break;
            }
        }

        private void DrawAssemblyValues(float width)
        {
            ToolPanel.Title(width, "코어", asset: selectedCore);
            switch (EquipmentPageFrame.PickRow(width, "코어", selectedCore.name, false, remove: "코어와 단 파츠를 모두 뺍니다", tip: "누르면 이 파츠를 편집합니다"))
            {
                case 1: EditEquippedPart(selectedCore); GUIUtility.ExitGUI(); break;
                case 2: RemoveCore(); GUIUtility.ExitGUI(); break;
            }

            int filled = 0, total = 0;
            float weight = selectedCore.weight;
            foreach (SlotNode node in nodes)
            {
                if (node.Depth == 0) { total++; if (node.Part != null) filled++; }
                if (node.Part != null) weight += node.Part.weight;
            }
            ToolPanel.Title(width, $"자리 {filled}/{total}");
            Rect bar = GUILayoutUtility.GetRect(width, 8f, GUILayout.Width(width));
            bar.height = 4f;
            ToolSkin.Box(bar, ToolSkin.Groove, 2f);
            if (filled > 0) ToolSkin.Box(new Rect(bar.x, bar.y, bar.width * filled / total, bar.height), ToolSkin.Better, 2f);
            int hidden = int.MaxValue;
            foreach (SlotNode node in nodes)
            {
                if (node.Depth > hidden) continue;
                bool folded = treeCollapsed.Contains(node.Key), on = node.Key == selectedSlotId;
                hidden = folded && node.HasChildren ? node.Depth : int.MaxValue;
                string label = (node.Slot.isRequired ? "● " : "") + GetSlotDisplayLabel(node.Slot, node.Index);
                int pressed = EquipmentPageFrame.PickRow(width, label, node.Part != null ? node.Part.name : node.Slot.isRequired ? "비어 있음 (꼭)" : "비어 있음", on, node.Depth,
                    node.Part != null ? "이 파츠를 뺍니다" : null, node.Part == null && node.Slot.isRequired ? ToolSkin.Changed : (Color?)null, $"{label}\n받는 태그: {TagText(node.Slot.acceptedTags)}", node.HasChildren ? !folded : (bool?)null);
                if (pressed == 1) selectedSlotId = on ? null : node.Key;
                if (pressed == 2) { RemovePart(node.Key); GUIUtility.ExitGUI(); }
                if (pressed == 3 && !treeCollapsed.Remove(node.Key)) treeCollapsed.Add(node.Key);
            }

            ToolPanel.Title(width, "합계", "바꾸면 바로 다시 셈");
            ToolValueRow.ReadOnly(width, "무게", $"{weight:0.##}kg");
            foreach (EquipmentStatModifier modifier in partModifiers)
                ToolValueRow.ReadOnly(width, modifier.statType, $"{modifier.value:+0.##;-0.##}", tip: modifier.modifierType.ToString());
            DrawContribution(width, equipped.TryGetValue(selectedSlotId ?? "", out PartInfo part) ? part : null);
        }

        private static void DrawContribution(float width, PartInfo part)
        {
            PartContribution given = part != null ? part.contribution : null;
            if (given == null || !given.hasDefense && !given.hasContainer && given.jamProbability == 0) return;
            ToolPanel.Title(width, part.name + "이(가) 더하는 것");
            if (given.hasDefense)
            {
                ToolValueRow.ReadOnly(width, "방어력", $"{given.defenseValue:+0;-0;0}");
                ToolValueRow.ReadOnly(width, "단단함", $"{given.hardness:+0;-0;0}");
            }
            if (given.hasContainer)
            {
                ToolValueRow.ReadOnly(width, "보관 칸", $"+{given.containerSlotCount}칸");
                ToolValueRow.ReadOnly(width, "담는 무게", $"{given.containerMaxWeight:0.#}kg");
            }
            if (given.jamProbability != 0) ToolValueRow.ReadOnly(width, "걸릴 가능성", $"{given.jamProbability:+0;-0}");
        }

        private void RemoveCore()
        {
            selectedCore = null;
            equipped.Clear();
            selectedSlotId = null;
            needRecompute = true;
            ClearPreviewInstances();
        }

        // ── 파츠 ──

        private void DrawWorkshopBrowser()
        {
            int pressed = frame.Actions(CrudNames, mainEquipment != null ? 7 : 1);
            wsBrowser.Begin();
            foreach (PartInfo part in partDataList) if (part != null && IsCoreAsset(part)) AddPart(part, "코어");
            foreach (PartInfo part in partDataList) if (part != null && !IsCoreAsset(part)) AddPart(part, GroupOf(part));
            string now = mainEquipment != null ? AssetDatabase.GetAssetPath(mainEquipment) : null;
            string next = wsBrowser.Draw(frame.Left, now, "파츠가 없습니다. 아래 새로 만들기를 누르세요.", "이름이나 태그로 찾기");
            if (next != now)
            {
                PartInfo picked = partDataList.Find(part => part != null && AssetDatabase.GetAssetPath(part) == next);
                if (picked != null) SelectWorkshopPart(picked);
                GUIUtility.ExitGUI();
            }
            switch (pressed)
            {
                case 0: CreatePartInfo(); break;
                case 1: DuplicatePartInfo(); break;
                case 2: DeletePartInfo(); break;
            }
        }

        private void AddPart(PartInfo part, string group)
        {
            PictureOf(part, out Sprite sprite, out Texture texture);
            wsBrowser.Add(group, new ToolPicture
            {
                Id = AssetDatabase.GetAssetPath(part), Label = part.name, Picture = sprite, Texture = texture,
                Edited = part == mainEquipment && wsIsDirty, Tip = $"{part.name}\n{TagText(part.partTags)}"
            }, TagText(part.partTags));
        }

        private static string GroupOf(PartInfo part)
        {
            if (part.partTags == null || part.partTags.Length == 0) return "태그 없음";
            foreach (var category in PartTagPresets.Categories)
                if (System.Array.IndexOf(category.tags, part.partTags[0]) >= 0) return category.categoryName;
            return "그 밖";
        }

        private void DrawWorkshopStrip()
        {
            Rect strip = frame.Strip();
            if (mainEquipment == null) { CenterNote(strip, "왼쪽에서 파츠를 고르세요."); return; }
            string key = AssetDatabase.GetAssetPath(mainEquipment);
            EquipmentPageFrame.StripTitle(ref strip, "이 파츠를 쓰는 장비");
            cards.Clear();
            foreach (EquipmentInfo data in dataList)
            {
                if (data == null || !IsEquipmentExtension(data)) continue;
                bool used = data.assembledCore == mainEquipment;
                string note = used ? "코어" : null;
                foreach (SlotPartEntry entry in data.assembledParts ?? System.Array.Empty<SlotPartEntry>())
                    if (entry.equippedPart == mainEquipment) { used = true; note = entry.slotId; break; }
                if (!used) continue;
                PictureOf(data.assembledCore, out Sprite sprite, out Texture texture);
                cards.Add(new ToolCard { Id = AssetDatabase.GetAssetPath(data), Label = NameOf(data), Note = note, Picture = sprite, Texture = texture, Tip = "누르면 이 장비를 엽니다" });
            }
            if (cards.Count == 0) { CenterNote(strip, "아직 쓰는 장비가 없습니다."); return; }
            string next = partStrip.Draw(strip, cards, null);
            if (next == null) return;
            EquipmentInfo picked = dataList.Find(data => data != null && AssetDatabase.GetAssetPath(data) == next);
            SelectEquipmentProject(picked);
            if (selectedEquipment == picked) SetTab(MainTab.Assembly);
            GUIUtility.ExitGUI();
        }

        private void DrawWorkshopView()
        {
            bool shown = mainEquipment != null && mainEquipment.contribution?.visualPrefab != null && viewport.Instances.Count > 0;
            if (!shown)
            {
                EditorGUI.DrawRect(frame.View, ToolSkin.View);
                CenterNote(frame.View, mainEquipment == null ? "왼쪽에서 파츠를 고르거나 새로 만드세요." : "오른쪽에서 그림 프리팹을 넣으면 미리보기가 나옵니다.");
                return;
            }
            if (Event.current.type != EventType.Repaint) { DrawViewToggles(); DrawPartPoints(); }
            viewport.RenderViewport(frame.View, DrawWorkshopMarkers, null);
            if (Event.current.type != EventType.Repaint) return;
            DrawPartPoints();
            DrawViewToggles();
            DrawHint("점을 끌면 자리가 옮겨집니다 · 초록 십자는 기준점, 연두는 붙는 점입니다");
        }

        private void DrawPartPoints()
        {
            PartSlot[] slots = mainEquipment.childSlots;
            Transform parent = viewport.Instances[0].transform;
            for (int i = 0; slots != null && i < slots.Length; i++)
            {
                Vector3 world = GetSlotWorldPosition(parent, slots[i]);
                if (!viewport.TryProject(frame.View, world, out Vector2 at)) continue;
                Vector2 before = at;
                bool on = wsSelectedSlotIdx == i;
                ToolHandleResult result = ToolHandles.Point(frame.View, ref at, showSlotNames || on ? GetSlotDisplayLabel(slots[i], i) : null, on, true, size: 22f, tip: TagText(slots[i].acceptedTags));
                if (result == ToolHandleResult.Pressed) wsSelectedSlotIdx = i;
                if (result != ToolHandleResult.Dragged) continue;
                int index = i;
                Vector3 shift = Quaternion.Inverse(parent.rotation) * viewport.ScreenToWorldShift(frame.View, world, at - before);
                EditPart(part => part.childSlots[index].localPosition += shift);
            }
        }

        private void DrawWorkshopMarkers()
        {
            Transform root = viewport.Instances[0].transform;
            PartSlot[] slots = mainEquipment.childSlots;
            for (int i = 0; slots != null && i < slots.Length; i++)
            {
                Vector3 at = GetSlotWorldPosition(root, slots[i]);
                gizmo.DrawConnectionLine(root.position, at, slots[i].isRequired ? RequiredColor : Color.gray);
                if (slots[i].isRequired) gizmo.DrawRequiredRing(at, GetSlotWorldRotation(root, slots[i]), EditorViewport.MARKER_RADIUS * viewport.zoom * .2f, RequiredColor);
            }

            float scale = EditorViewport.MARKER_RADIUS * viewport.zoom * .25f;
            gizmo.DrawPivotMarker(root.position, root.rotation, scale, new Color(.2f, .9f, .4f), new Color(.3f, .5f, 1f), viewport.is2D);
            Vector3 offset = mainEquipment.contribution.visualOffset, turn = mainEquipment.contribution.visualRotationOffset;
            bool moved = offset.sqrMagnitude > .0001f, turned = turn.sqrMagnitude > .0001f;
            if (moved || turned)
                gizmo.DrawOffsetMarker(root.position, root.position + root.rotation * offset, root.rotation * Quaternion.Euler(turn), scale, new Color(.4f, 1f, .5f), viewport.is2D, moved);
        }

        private void DrawWorkshopBody()
        {
            ToolPanel.Header(frame.Header, mainEquipment != null ? mainEquipment.name + (IsCoreAsset(mainEquipment) ? " · 코어" : " · 파츠") : "파츠");
            float width = ToolPanel.BeginBody(frame.Body, ref wsBodyScroll);
            if (mainEquipment == null) ToolPanel.Note(width, "파츠를 고르면 값이 나옵니다.");
            else DrawWorkshopValues(width);
            fileOpen = ToolPanel.Fold(width, fileOpen, "파일");
            if (fileOpen)
            {
                bool any = mainEquipment != null;
                int pressed = ToolButtons.WrapActions(width, any ? FileActions : FileActionsWithoutPart);
                // 창을 띄우는 일이라 그리기가 끝난 뒤에 한다.
                if (pressed >= 0) Later((any ? pressed : pressed + 3) switch
                {
                    0 => RenameEquipmentInfo,
                    1 => () => EditorGUIUtility.PingObject(mainEquipment),
                    2 => ExportToJson,
                    3 => ImportFromJson,
                    _ => (System.Action)RefreshDataList
                });
            }
            ToolPanel.EndBody();
            switch (ToolPanel.Save(frame.SaveRow, wsChanges.Count))
            {
                case ToolSaveAction.Save: SaveWorkshop(); break;
                case ToolSaveAction.RevertAll: RevertWorkshop(); break;
            }
        }

        private void DrawWorkshopValues(float width)
        {
            SerializedObject now = mainSerializedObj;
            // 불러온 .part는 고칠 수 없다고 표시되어 칸이 잠기므로 그 표시만 내린다. 저장은 파일에 직접 한다.
            if ((mainEquipment.hideFlags & HideFlags.NotEditable) != 0) mainEquipment.hideFlags &= ~HideFlags.NotEditable;
            now.Update();
            SerializedProperty given = now.FindProperty("contribution"), old = wsSavedObj?.FindProperty("contribution");
            Object prefab = given.FindPropertyRelative("visualPrefab").objectReferenceValue;

            ToolPanel.Title(width, "기본", UsedText(), true, mainEquipment);
            Row("icon");
            Row("weight");
            ToolPanel.Title(width, "그림");
            partRows.Fields(width, given, old, "visualPrefab");
            if (ToolButtons.WrapActions(width, new[] { "프로젝트에서 프리팹 고르기" }) == 0)
            {
                visualPrefabPickerControlId = GUIUtility.GetControlID(FocusType.Passive);
                EditorGUIUtility.ShowObjectPicker<GameObject>(prefab is Renderer renderer ? renderer.gameObject : null, false, "t:Prefab", visualPrefabPickerControlId);
            }
            partRows.Fields(width, given, old, "visualOffset", "visualRotationOffset");

            ToolPanel.Title(width, "파츠 태그");
            DrawTags(width, mainEquipment.partTags, (part, tags) => part.partTags = tags);

            DrawSlotRows(width, now);

            ToolPanel.Title(width, "이 파츠가 더하는 것");
            partRows.Fields(width, given, old, "hasDefense");
            if (given.FindPropertyRelative("hasDefense").boolValue) partRows.Fields(width, given, old, "defenseValue", "hardness");
            partRows.Fields(width, given, old, "hasContainer");
            if (given.FindPropertyRelative("hasContainer").boolValue) partRows.Fields(width, given, old, "containerSlotCount", "containerMaxWeight", "allowedCategories");
            partRows.Fields(width, given, old, "jamProbability");

            rareOpen = ToolPanel.Fold(width, rareOpen, "가끔 쓰는 값");
            if (rareOpen) partRows.Fields(width, given, old, "variants", "sounds");

            if (!now.ApplyModifiedProperties()) return;
            MarkWorkshopDirty();
            if (mainEquipment.contribution.visualPrefab != prefab) RebuildWorkshopPreview();

            void Row(string path) => partRows.Draw(width, now.FindProperty(path), wsSavedObj?.FindProperty(path));
        }

        private string UsedText()
        {
            int count = 0;
            foreach (EquipmentInfo data in dataList)
                if (data != null && (data.assembledCore == mainEquipment || data.assembledParts != null && System.Array.Exists(data.assembledParts, entry => entry.equippedPart == mainEquipment))) count++;
            return count > 1 ? $"장비 {count}개가 함께 바뀜" : null;
        }

        private void DrawSlotRows(float width, SerializedObject now)
        {
            PartSlot[] slots = mainEquipment.childSlots ?? System.Array.Empty<PartSlot>();
            ToolPanel.Title(width, $"자리 {slots.Length}개");
            SerializedProperty list = now.FindProperty("childSlots"), savedList = wsSavedObj?.FindProperty("childSlots");
            for (int i = 0; i < slots.Length && i < list.arraySize; i++)
            {
                int index = i;
                bool on = wsSelectedSlotIdx == i;
                int pressed = EquipmentPageFrame.PickRow(width, (slots[i].isRequired ? "● " : "") + GetSlotDisplayLabel(slots[i], i), TagText(slots[i].acceptedTags), on, remove: "이 자리를 없앱니다");
                if (pressed == 1) wsSelectedSlotIdx = on ? -1 : i;
                if (pressed == 2)
                {
                    EditPart(part => ArrayUtility.RemoveAt(ref part.childSlots, index));
                    wsSelectedSlotIdx = wsSelectedSlotIdx == i ? -1 : wsSelectedSlotIdx > i ? wsSelectedSlotIdx - 1 : wsSelectedSlotIdx;
                    GUIUtility.ExitGUI();
                }
                if (!on) continue;
                SerializedProperty slot = list.GetArrayElementAtIndex(i), old = savedList != null && i < savedList.arraySize ? savedList.GetArrayElementAtIndex(i) : null;
                partRows.Fields(width, slot, old, "isRequired", "localPosition", "localRotation");
                ToolPanel.Note(width, "이 자리가 받는 태그");
                DrawTags(width, slots[i].acceptedTags, (part, tags) => part.childSlots[index].acceptedTags = tags);
                string link = slots[i].connectToTag;
                ToolPanel.Note(width, "이 자리와 잇는 대상");
                int action = ToolButtons.WrapActions(width, string.IsNullOrEmpty(link) ? new[] { "태그 고르기" } : new[] { link + " ×", "바꾸기" });
                if (action == 0 && !string.IsNullOrEmpty(link)) { EditPart(part => part.childSlots[index].connectToTag = null); GUIUtility.ExitGUI(); }
                if (action >= 0) ShowSingleTagMenu(link, tag => Later(() => EditPart(part => part.childSlots[index].connectToTag = tag)));
                partRows.Fields(width, slot, old, "connectVisualPrefab");
            }
            if (ToolButtons.WrapActions(width, new[] { "+ 자리 더하기" }) != 0) return;
            EditPart(part =>
            {
                part.childSlots ??= System.Array.Empty<PartSlot>();
                ArrayUtility.Add(ref part.childSlots, new PartSlot { acceptedTags = System.Array.Empty<string>() });
            });
            wsSelectedSlotIdx = mainEquipment.childSlots.Length - 1;
            GUIUtility.ExitGUI();
        }

        private void DrawTags(float width, string[] tags, System.Action<PartInfo, string[]> set)
        {
            tags ??= System.Array.Empty<string>();
            var labels = new string[tags.Length + 1];
            for (int i = 0; i < tags.Length; i++) labels[i] = tags[i] + " ×";
            labels[tags.Length] = "+ 태그";
            int pressed = ToolButtons.WrapActions(width, labels);
            if (pressed < 0) return;
            if (pressed == tags.Length)
            {
                ShowTagDropdownMenu(tags, next => Later(() => EditPart(part => set(part, next))));
                return;
            }
            ArrayUtility.RemoveAt(ref tags, pressed);
            EditPart(part => set(part, tags));
            GUIUtility.ExitGUI();
        }

        private void HandleKeyboardInput()
        {
            Event e = Event.current;
            if (e.type != EventType.KeyDown || EditorGUIUtility.editingTextField) return;
            if (currentTab == MainTab.Workshop)
            {
                if (e.control && e.keyCode == KeyCode.N) { e.Use(); CreatePartInfo(); }
                else if (e.control && e.keyCode == KeyCode.D) { e.Use(); DuplicatePartInfo(); }
                else if (e.keyCode == KeyCode.Delete && mainEquipment != null) { e.Use(); DeletePartInfo(); }
                return;
            }
            if (e.keyCode == KeyCode.Escape)
            {
                selectedSlotId = null;
                e.Use();
            }
            else if (e.keyCode == KeyCode.Delete && !string.IsNullOrEmpty(selectedSlotId) && equipped.ContainsKey(selectedSlotId))
            {
                RemovePart(selectedSlotId);
                e.Use();
            }
        }
    }
}
