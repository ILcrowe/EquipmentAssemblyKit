using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    /// <summary>
    /// 파츠를 먼저 가져와 참조가 생긴 뒤 완성품을 저장한다. 양쪽을 읽어 확인한 뒤에만 Commit한다.
    /// 중간에 예외가 나면 기존 파일의 내용과 GUID를 보존한 채 되돌린다.
    /// </summary>
    public sealed class EquipmentSourceBatch : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static int openCount;
        private readonly Dictionary<string, string> pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, byte[]> originals = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> removed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private bool committed, disposed;

        /// <summary>이 묶음이 직접 가져오는 동안 자동 색인에서 중간 상태를 읽지 않도록 한다.</summary>
        public static bool IsActive => openCount != 0;

        /// <summary>자동 새로 고침이 꺼져 있어도 이전에 가져온 값으로 외부 변경을 덮어쓰지 않는다.</summary>
        public static void RefreshSources(IEnumerable<string> paths)
        {
            if (IsActive) throw new InvalidOperationException("저장 도중에는 다른 원본을 열 수 없습니다.");
            var changedList = new List<string>();
            foreach (string path in paths)
            {
                if (!path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".equipment", StringComparison.OrdinalIgnoreCase)) continue;
                var source = AssetDatabase.LoadAssetAtPath<ScriptableObject>(path);
                if (source != null && EditorUtility.IsDirty(source))
                    throw new InvalidOperationException("저장하지 않은 변경이 있습니다. " + path);
                if (source == null || EquipmentGuidSerializer.ToJson(source) != File.ReadAllText(path))
                    changedList.Add(path);
            }
            ImportFiles(changedList);
        }

        public EquipmentSourceBatch()
        {
            if (IsActive) throw new InvalidOperationException("이미 장비 원본을 저장하고 있습니다.");
            openCount++;
        }

        /// <summary>호출 시점의 값을 복사한다. 호출자는 임시 오브젝트를 바로 해제해도 된다.</summary>
        public void Stage(string path, ScriptableObject asset)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            path = CheckPath(path);
            bool part = path.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
            if (part ? !(asset is PartInfo) : !(asset is EquipmentInfo))
                throw new ArgumentException("확장자와 자료 형식이 다릅니다. " + path);
            pending.Add(path, EquipmentGuidSerializer.ToJson(asset));
        }

        /// <summary>저장 성공 전까지는 원래 GUID로 되돌릴 수 있게 따로 둔다.</summary>
        public void Remove(string path) => pending.Add(CheckPath(path), null);

        private string CheckPath(string path)
        {
            if (disposed || committed) throw new InvalidOperationException("이미 닫힌 저장 작업입니다.");
            path = path?.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)
                || path.Contains("/../") || path.Contains("/./") || path.Contains("//") || path.Contains(":")
                || !(path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".equipment", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("장비 원본 경로를 확인하세요. " + path);
            if (removed.ContainsKey(path)) throw new InvalidOperationException("제거한 원본은 같은 저장 작업에서 다시 쓸 수 없습니다. " + path);
            return path;
        }

        /// <summary>바뀐 파일만 반영한다. 파츠와 완성품 사이는 반드시 한 번 끊어서 가져온다.</summary>
        public void Import()
        {
            if (disposed || committed) throw new InvalidOperationException("이미 닫힌 저장 작업입니다.");
            var changedList = new List<string>();
            foreach (var entry in pending)
            {
                string path = entry.Key;
                bool exists = File.Exists(path);
                if (entry.Value == null)
                {
                    if (!exists) continue;
                    string backup = AssetDatabase.GenerateUniqueAssetPath("Assets/AssemblyRollback_" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
                    Move(path, backup);
                    removed.Add(path, backup);
                    continue;
                }
                if (exists && File.ReadAllText(path) == entry.Value && AssetDatabase.LoadMainAssetAtPath(path) != null) continue;
                string directory = Path.GetDirectoryName(path).Replace('\\', '/');
                EnsureFolder(directory);
                if (!originals.ContainsKey(path)) originals.Add(path, exists ? File.ReadAllBytes(path) : null);
                File.WriteAllText(path, entry.Value, Utf8);
                changedList.Add(path);
            }
            ImportFiles(changedList);
            pending.Clear();
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            if (Directory.Exists(folder)) AssetDatabase.ImportAsset(folder, ImportAssetOptions.ForceSynchronousImport);
            else
            {
                EnsureFolder(parent);
                AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
            }
            if (!AssetDatabase.IsValidFolder(folder)) throw new IOException("폴더를 만들지 못했습니다. " + folder);
        }

        private static void ImportFiles(List<string> paths)
        {
            if (paths.Count == 0) return;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths)
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
            finally { AssetDatabase.StopAssetEditing(); }
            foreach (string path in paths)
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ? !(asset is PartInfo) : !(asset is EquipmentInfo))
                    throw new InvalidDataException("장비 원본을 가져오지 못했습니다. " + path);
            }
        }

        private static void Move(string from, string to)
        {
            string error = AssetDatabase.MoveAsset(from, to);
            if (!string.IsNullOrEmpty(error)) throw new IOException(error);
        }

        private static void Trash(string path)
        {
            if (File.Exists(path) && !AssetDatabase.MoveAssetToTrash(path))
                Debug.LogError("장비 파일을 휴지통으로 옮기지 못했습니다. " + path);
        }

        public void Commit()
        {
            if (disposed || committed || pending.Count != 0) throw new InvalidOperationException("저장 작업이 끝났거나 아직 가져오지 않은 파일이 있습니다.");
            committed = true;
            foreach (string path in removed.Values) Trash(path);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (committed) return;
                foreach (var entry in removed) Move(entry.Value, entry.Key);
                var parts = new List<string>();
                var equipment = new List<string>();
                foreach (var entry in originals)
                {
                    if (entry.Value == null) { Trash(entry.Key); continue; }
                    File.WriteAllBytes(entry.Key, entry.Value);
                    (entry.Key.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ? parts : equipment).Add(entry.Key);
                }
                ImportFiles(parts);
                ImportFiles(equipment);
            }
            finally { openCount--; }
        }
    }
}
