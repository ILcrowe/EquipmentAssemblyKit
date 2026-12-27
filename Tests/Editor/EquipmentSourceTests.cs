using System;
using System.Collections.Generic;
using System.IO;
using lLCroweTool.EquipmentAssemblyKit.EditorOnly;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace lLCroweTool.EquipmentAssemblyKit.Tests
{
    public sealed class EquipmentSourceTests
    {
        private readonly List<ScriptableObject> transientList = new List<ScriptableObject>();
        private string folder;

        private T Create<T>() where T : ScriptableObject
        {
            var asset = ScriptableObject.CreateInstance<T>();
            transientList.Add(asset);
            return asset;
        }

        private PartInfo Part(string id, string tag, params PartSlot[] slots)
        {
            var part = Create<PartInfo>();
            part.id = id;
            part.partTags = new[] { tag };
            part.childSlots = slots;
            part.contribution = new PartContribution();
            return part;
        }

        private static PartSlot Slot(string id, string tag) =>
            new PartSlot { slotId = id, acceptedTags = new[] { tag } };

        [TearDown]
        public void TearDown()
        {
            foreach (var asset in transientList) if (asset != null) Object.DestroyImmediate(asset);
            transientList.Clear();
            if (folder != null && AssetDatabase.IsValidFolder(folder))
                Assert.That(AssetDatabase.MoveAssetToTrash(folder), Is.True);
            folder = null;
        }

        [Test]
        public void NestedReplacement_PreservesCompatibleChildren_AndRejectsInvalidParent()
        {
            var entries = new List<SlotPartEntry>();
            var roots = new[] { Slot("mount", "rail") };
            var first = Part("one", "rail", Slot("side", "sight"));
            var next = Part("two", "rail", Slot("side", "sight"));
            var plain = Part("plain", "rail");
            var sight = Part("scope", "sight");
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount/side", sight), Is.False);
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount", first), Is.True);
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount/side", sight), Is.True);
            entries.Reverse();
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount", sight), Is.False);
            Assert.That(entries[1].equippedPart, Is.SameAs(first));
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount", next), Is.True);
            Assert.That(entries[0].equippedPart, Is.SameAs(sight));
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount", plain), Is.True);
            Assert.That(entries.Count, Is.EqualTo(1));
            Assert.That(AssemblyAssembler.TrySetPart(roots, entries, "mount", null), Is.True);
            Assert.That(entries, Is.Empty);
        }

        [Test]
        public void SourceImport_RestoresSlotStructReferences_AndAbandonedEditsKeepGuids()
        {
            folder = "Assets/AssemblyKitTest_" + Guid.NewGuid().ToString("N");
            string corePath = folder + "/core.part", childPath = folder + "/child.part";
            string equipmentPath = folder + "/example.equipment";
            using (var batch = new EquipmentSourceBatch())
            {
                batch.Stage(corePath, Part("core", "body", Slot("mount", "rail")));
                batch.Stage(childPath, Part("child", "rail"));
                batch.Import();
                var result = Create<EquipmentInfo>();
                result.useCoreSlots = true;
                result.assembledCore = AssetDatabase.LoadAssetAtPath<PartInfo>(corePath);
                result.assembledParts = new[] { new SlotPartEntry
                {
                    slotId = "mount", equippedPart = AssetDatabase.LoadAssetAtPath<PartInfo>(childPath)
                } };
                batch.Stage(equipmentPath, result);
                batch.Import();
                batch.Commit();
            }

            var source = AssetDatabase.LoadAssetAtPath<EquipmentInfo>(equipmentPath);
            Assert.That(source.rootSlots[0].slotId, Is.EqualTo("mount"));
            Assert.That(source.assembledParts[0].equippedPart.id, Is.EqualTo("child"));
            Assert.That(EquipmentGuidSerializer.ToJson(source), Is.EqualTo(File.ReadAllText(equipmentPath)));
            string coreText = File.ReadAllText(corePath);
            string guid = AssetDatabase.AssetPathToGUID(equipmentPath);
            using (var abandoned = new EquipmentSourceBatch())
            {
                abandoned.Stage(corePath, Part("core", "body", Slot("newMount", "other")));
                abandoned.Remove(equipmentPath);
                abandoned.Import();
                Assert.That(File.Exists(equipmentPath), Is.False);
            }
            Assert.That(AssetDatabase.AssetPathToGUID(equipmentPath), Is.EqualTo(guid));
            Assert.That(File.ReadAllText(corePath), Is.EqualTo(coreText));
            var restored = AssetDatabase.LoadAssetAtPath<EquipmentInfo>(equipmentPath);
            Assert.That(restored.assembledParts[0].equippedPart.id, Is.EqualTo("child"));
            Assert.That(restored.rootSlots[0].slotId, Is.EqualTo("mount"));
        }
    }
}
