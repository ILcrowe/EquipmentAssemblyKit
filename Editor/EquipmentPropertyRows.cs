using System;
using System.Collections.Generic;
using EditorToolKit;
using UnityEditor;
using UnityEngine;

namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    /// <summary>
    /// SerializedProperty를 값 줄로 편다. 묶음은 안쪽 칸을 하나씩, 위치는 x·y로, 배열은 접는 줄로 그린다.
    /// 이름·범위는 describe가 정한다. 그린 뒤 부르는 쪽이 ApplyModifiedProperties를 부른다.
    /// </summary>
    public sealed class EquipmentPropertyRows
    {
        private static readonly string[] AxisNames = { "x", "y", "z" };
        private readonly Func<SerializedProperty, ToolValue> describe;
        private readonly HashSet<string> open = new HashSet<string>();
        /// <summary>이 이름의 칸은 그리지 않는다.</summary>
        public readonly HashSet<string> Skip = new HashSet<string>();

        public EquipmentPropertyRows(Func<SerializedProperty, ToolValue> describe) { this.describe = describe; }

        /// <summary>group 안의 칸들을 names 순서로. saved는 저장된 값의 같은 묶음이고 새로 만든 것이면 null이다.</summary>
        public void Fields(float width, SerializedProperty group, SerializedProperty saved, params string[] names)
        {
            foreach (string name in names) Draw(width, group.FindPropertyRelative(name), saved?.FindPropertyRelative(name));
        }

        public void Draw(float width, SerializedProperty now, SerializedProperty saved)
        {
            if (now == null || Skip.Contains(now.name)) return;
            ToolValue info = describe(now);
            switch (now.propertyType)
            {
                case SerializedPropertyType.Vector2:
                case SerializedPropertyType.Vector3:
                case SerializedPropertyType.Vector2Int:
                case SerializedPropertyType.Vector3Int:
                    int axes = now.propertyType == SerializedPropertyType.Vector2 || now.propertyType == SerializedPropertyType.Vector2Int ? 2 : 3;
                    string title = info.Label;
                    for (int i = 0; i < axes; i++)
                    {
                        info.Label = title + " " + AxisNames[i];
                        ToolValueRow.Property(width, in info, now.FindPropertyRelative(AxisNames[i]), saved?.FindPropertyRelative(AxisNames[i]));
                    }
                    return;
                case SerializedPropertyType.ObjectReference:
                    Reference(width, in info, now, saved);
                    return;
                case SerializedPropertyType.Generic when now.isArray:
                    List(width, in info, now, saved);
                    return;
                case SerializedPropertyType.Generic:
                    Children(width, now, saved);
                    return;
                default:
                    ToolValueRow.Property(width, in info, now, saved);
                    return;
            }
        }

        public void Children(float width, SerializedProperty now, SerializedProperty saved)
        {
            SerializedProperty child = now.Copy(), end = now.GetEndProperty();
            if (!child.NextVisible(true)) return;
            while (!SerializedProperty.EqualContents(child, end))
            {
                Draw(width, child.Copy(), saved?.FindPropertyRelative(child.name));
                if (!child.NextVisible(false)) return;
            }
        }

        // PropertyField는 [Header]까지 한 줄 안에 그려 칸이 밀리므로 자산 칸만 그린다.
        private static void Reference(float width, in ToolValue info, SerializedProperty now, SerializedProperty saved)
        {
            bool revert = ToolValueRow.Custom(width, in info, saved != null && now.objectReferenceValue != saved.objectReferenceValue, out Rect body);
            EditorGUI.ObjectField(new Rect(body.x, body.y + 4f, body.width, 20f), now, GUIContent.none);
            if (revert) now.objectReferenceValue = saved.objectReferenceValue;
        }

        private void List(float width, in ToolValue info, SerializedProperty now, SerializedProperty saved)
        {
            string path = now.propertyPath;
            bool shown = open.Contains(path), revert = ToolValueRow.Custom(width, in info, saved != null && !SerializedProperty.DataEquals(now, saved), out Rect body);
            if (ToolButtons.Button(new Rect(body.x, body.y + 2f, Mathf.Min(120f, body.width), body.height - 4f), (shown ? "▼ " : "▶ ") + now.arraySize + "개"))
            {
                if (shown) open.Remove(path); else open.Add(path);
            }
            if (revert) { now.serializedObject.CopyFromSerializedProperty(saved); return; }
            if (!shown) return;
            float label = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 110f;
            using (new GUILayout.VerticalScope(GUILayout.Width(width)))
            {
                now.isExpanded = true;
                EditorGUILayout.PropertyField(now, new GUIContent(info.Label), true);
            }
            EditorGUIUtility.labelWidth = label;
        }

        /// <summary>저장된 값과 다른 칸의 경로를 모은다. 배열은 안쪽까지, 글은 한 칸으로 센다.</summary>
        public static void CollectChanges(SerializedObject now, SerializedObject saved, List<string> results)
        {
            results.Clear();
            SerializedProperty item = now.GetIterator();
            bool enter = true;
            while (item.NextVisible(enter))
            {
                enter = false;
                if (item.propertyPath == "m_Script") continue;
                SerializedProperty old = saved.FindProperty(item.propertyPath);
                if (old == null) { results.Add(item.propertyPath); continue; }
                if (SerializedProperty.DataEquals(item, old)) continue;
                enter = item.propertyType == SerializedPropertyType.Generic;
                // 배열 길이만 늘어난 것은 새로 생긴 칸이 따로 세어진다.
                if (!enter && !(item.propertyType == SerializedPropertyType.ArraySize && item.intValue > old.intValue)) results.Add(item.propertyPath);
            }
        }
    }
}
