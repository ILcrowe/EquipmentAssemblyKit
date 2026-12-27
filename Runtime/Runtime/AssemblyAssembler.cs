using System.Collections.Generic;

namespace lLCroweTool.EquipmentAssemblyKit
{
    /// <summary>
    /// 범용 조립 유틸리티. Stateless static.
    /// 태그 호환성, 필수 파츠 체크, 무게 계산 등 Equipment/Vehicle/Robot 공용 로직.
    /// Equipment 전용(스탯 수정자 수집)은 EquipmentAssembler에 남아있다.
    /// </summary>
    public static class AssemblyAssembler
    {
        /// <summary>
        /// Tag 호환성 체크. 슬롯의 acceptedTags와 파츠의 partTags가 하나라도 겹치면 호환.
        /// </summary>
        public static bool IsCompatible(in PartSlot slot, in PartInfo part) =>
            IsCompatibleWithTags(in slot, part != null ? part.partTags : null);

        /// <summary>아직 파츠 에셋이 없는 편집 초안도 장착과 같은 태그 판정을 쓴다.</summary>
        public static bool IsCompatibleWithTags(in PartSlot slot, string[] partTags)
        {
            if (slot.acceptedTags == null || slot.acceptedTags.Length == 0) return true;
            if (partTags == null || partTags.Length == 0) return false;

            for (int i = 0; i < slot.acceptedTags.Length; i++)
            {
                for (int j = 0; j < partTags.Length; j++)
                {
                    if (slot.acceptedTags[i] == partTags[j])
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 전체 슬롯 경로를 저장하는 조립 초안에서 파츠를 교체한다. null은 빼기.
        /// 실패 시 원본을 유지하며, 교체 뒤에도 새 부모에 맞는 하위 파츠는 남긴다.
        /// </summary>
        public static bool TrySetPart(PartSlot[] rootSlots, List<SlotPartEntry> entryList, string path, PartInfo replacement)
        {
            if (entryList == null || string.IsNullOrEmpty(path) ||
                !TryResolveSlot(rootSlots, entryList, path, out PartSlot slot)) return false;
            int index = FindEntry(entryList, path, path.Length);
            if (replacement == null)
            {
                if (index < 0) return false;
                entryList.RemoveAt(index);
            }
            else
            {
                if (!IsCompatible(in slot, replacement)) return false;
                var entry = new SlotPartEntry { slotId = path, equippedPart = replacement };
                if (index < 0) entryList.Add(entry);
                else entryList[index] = entry;
            }

            // 목록 순서와 무관하게 조상까지 검사해야, 부모보다 먼저 저장된 손자도 함께 정리된다.
            for (int child = entryList.Count - 1; child >= 0; child--)
            {
                SlotPartEntry entry = entryList[child];
                if (entry.equippedPart == null || !TryResolveSlot(rootSlots, entryList, entry.slotId, out PartSlot target) ||
                    !IsCompatible(in target, entry.equippedPart)) entryList.RemoveAt(child);
            }
            return true;
        }

        private static bool TryResolveSlot(PartSlot[] slots, List<SlotPartEntry> entryList, string path, out PartSlot slot)
        {
            slot = default;
            if (string.IsNullOrEmpty(path)) return false;
            int start = 0;
            while (slots != null && start < path.Length)
            {
                int end = path.IndexOf('/', start);
                if (end < 0) end = path.Length;
                if (end == start) return false;
                int index = 0;
                for (; index < slots.Length; index++)
                {
                    string id = slots[index].slotId;
                    if (id != null && id.Length == end - start && string.CompareOrdinal(path, start, id, 0, id.Length) == 0) break;
                }
                if (index == slots.Length) return false;
                slot = slots[index];
                if (end == path.Length) return true;
                int parent = FindEntry(entryList, path, end);
                if (parent < 0) return false;
                PartInfo part = entryList[parent].equippedPart;
                if (part == null || !IsCompatible(in slot, part)) return false;
                slots = part.childSlots;
                start = end + 1;
            }
            return false;
        }

        // 문자열을 새로 자르지 않고 경로의 앞부분과 일치하는 항목 검색.
        private static int FindEntry(List<SlotPartEntry> entryList, string path, int length)
        {
            for (int index = 0; index < entryList.Count; index++)
            {
                string id = entryList[index].slotId;
                if (id != null && id.Length == length && string.CompareOrdinal(path, 0, id, 0, length) == 0) return index;
            }
            return -1;
        }

        /// <summary>
        /// 필수 파츠가 모두 채워졌는지 체크한다.
        /// </summary>
        public static bool HasRequiredParts(PartSlot[] slots)
        {
            if (slots == null) return true;

            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].isRequired && slots[i].IsEmpty)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 총 무게 계산 (베이스 무게 + 파츠 무게 재귀 합산)
        /// </summary>
        public static float CalculateTotalWeight(float baseWeight, PartData[] parts)
        {
            float weight = baseWeight;

            if (parts == null) return weight;

            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                weight += CalculatePartWeightRecursive(parts[i]);
            }

            return weight > 0f ? weight : 0f;
        }

        private static float CalculatePartWeightRecursive(PartData part)
        {
            if (part == null) return 0f;

            float weight = part.source.weight;

            if (part.childParts != null)
            {
                for (int i = 0; i < part.childParts.Length; i++)
                {
                    weight += CalculatePartWeightRecursive(part.childParts[i]);
                }
            }

            return weight;
        }
    }
}
