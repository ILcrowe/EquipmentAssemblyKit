using System.Collections.Generic;
using EditorToolKit;
using UnityEditor;
using UnityEngine;

namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    /// <summary>
    /// 그림 여러 장을 미터 자리에 겹쳐 보이는 미리보기. 자리는 +y가 위(앞)이고 각도는 반시계 방향이다.
    /// 부르는 순서: Begin → Add·Include → Fit → Draw → Point.
    /// </summary>
    public sealed class EquipmentPictureStage
    {
        private struct Layer
        {
            public string Owner;
            public Sprite Sprite;
            public Vector2 Center, Size;
            public float Angle, Order;
            public bool Flip, Before;
            public int Index;
        }

        private static readonly float[] ReachArray = { 0f, 34f, 62f, 90f, 118f, 150f };
        private readonly List<Layer> layers = new List<Layer>();
        private readonly List<Vector2> points = new List<Vector2>();
        private readonly List<Rect> tags = new List<Rect>();
        private Rect world, fitView;
        private bool any, turned;
        private string fitKey;
        private Vector2 middle;
        private float scale = 100f;

        /// <summary>켜면 세로로 긴 것을 눕혀 앞(+y)이 오른쪽을 보게 한다.</summary>
        public bool TurnLong;
        public bool Turned => turned;
        public bool Empty => layers.Count == 0;

        public void Begin() { layers.Clear(); points.Clear(); tags.Clear(); any = false; }

        /// <summary>그림 원래 크기와 붙는 점을 그대로 쓴다. before는 고치기 전 모습이다.</summary>
        public void Add(string owner, Sprite sprite, Vector2 at, Vector2 size, float angle, bool flip, float order, bool before = false)
        {
            if (sprite == null) return;
            Vector2 full = sprite.rect.size / sprite.pixelsPerUnit, center = full * .5f - sprite.pivot / sprite.pixelsPerUnit;
            center = Vector2.Scale(center, size);
            if (flip) center.x = -center.x;
            Put(owner, sprite, at + (Vector2)(Quaternion.Euler(0f, 0f, angle) * center), Vector2.Scale(full, size), angle, flip, order, before);
        }

        /// <summary>차지하는 자리를 직접 정한다(저장하지 않은 크기로 그릴 때).</summary>
        public void Add(string owner, Sprite sprite, Rect area, bool flip, float order, bool before = false)
        {
            if (sprite != null) Put(owner, sprite, area.center, area.size, 0f, flip, order, before);
        }

        private void Put(string owner, Sprite sprite, Vector2 center, Vector2 size, float angle, bool flip, float order, bool before)
        {
            size = new Vector2(Mathf.Abs(size.x), Mathf.Abs(size.y));
            layers.Add(new Layer { Owner = owner, Sprite = sprite, Center = center, Size = size, Angle = angle, Flip = flip, Order = order, Before = before, Index = layers.Count });
            float cos = Mathf.Abs(Mathf.Cos(angle * Mathf.Deg2Rad)), sin = Mathf.Abs(Mathf.Sin(angle * Mathf.Deg2Rad));
            Grow(new Rect(0f, 0f, size.x * cos + size.y * sin, size.x * sin + size.y * cos) { center = center });
        }

        /// <summary>점이 화면 밖으로 나가지 않고 이름표가 다른 점을 덮지 않게 미리 알린다.</summary>
        public void Include(Vector2 at) { points.Add(at); Grow(new Rect(at, Vector2.zero)); }

        private void Grow(Rect area)
        {
            world = any ? Rect.MinMaxRect(Mathf.Min(world.xMin, area.xMin), Mathf.Min(world.yMin, area.yMin), Mathf.Max(world.xMax, area.xMax), Mathf.Max(world.yMax, area.yMax)) : area;
            any = true;
        }

        /// <summary>보이는 크기를 정한다. key가 같은 것을 끄는 동안에는 바꾸지 않아 점이 마우스를 벗어나지 않는다.</summary>
        public void Fit(Rect view, string key, float margin = 64f)
        {
            if (!any || GUIUtility.hotControl != 0 && key == fitKey && view == fitView) return;
            fitKey = key; fitView = view;
            turned = TurnLong && world.height > world.width * 1.3f;
            middle = world.center;
            Vector2 size = turned ? new Vector2(world.height, world.width) : world.size;
            scale = Mathf.Min((view.width - margin * 2f) / Mathf.Max(.01f, size.x), (view.height - margin * 2f) / Mathf.Max(.01f, size.y));
            scale = Mathf.Clamp(scale, 1f, 1200f);
        }

        public Vector2 ToScreen(Vector2 at)
        {
            at = (at - middle) * scale;
            return fitView.center + (turned ? new Vector2(at.y, at.x) : new Vector2(at.x, -at.y));
        }

        public Vector2 ToWorld(Vector2 at)
        {
            at = (at - fitView.center) / scale;
            return middle + (turned ? new Vector2(at.y, at.x) : new Vector2(at.x, -at.y));
        }

        /// <summary>그림을 그리고 picked가 가진 그림에 흰 테를 두른다.</summary>
        public void Draw(string picked = null)
        {
            if (Event.current.type != EventType.Repaint) return;
            layers.Sort((a, b) => a.Before != b.Before ? a.Before.CompareTo(b.Before) : a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Index.CompareTo(b.Index));
            Color color = GUI.color;
            Matrix4x4 matrix = GUI.matrix;
            Rect outline = default;
            bool found = false;
            foreach (Layer layer in layers)
            {
                Rect at = Area(in layer), full = layer.Sprite.rect;
                Texture2D texture = layer.Sprite.texture;
                if (texture == null) continue;
                GUI.color = layer.Before ? new Color(1f, .72f, .4f, .45f) : color;
                // GUI는 시계 방향이 +다.
                float turn = -layer.Angle + (turned ? 90f : 0f);
                if (turn != 0f) GUIUtility.RotateAroundPivot(turn, at.center);
                GUI.DrawTextureWithTexCoords(at, texture, new Rect((layer.Flip ? full.xMax : full.xMin) / texture.width, full.y / texture.height,
                    (layer.Flip ? -full.width : full.width) / texture.width, full.height / texture.height), true);
                GUI.matrix = matrix;
                if (layer.Before || picked == null || layer.Owner != picked) continue;
                Rect box = Box(in layer);
                outline = found ? Rect.MinMaxRect(Mathf.Min(outline.xMin, box.xMin), Mathf.Min(outline.yMin, box.yMin), Mathf.Max(outline.xMax, box.xMax), Mathf.Max(outline.yMax, box.yMax)) : box;
                found = true;
            }
            GUI.color = color;
            if (found) ToolSkin.Outline(ToolLayout.Inset(outline, -4f, -4f), Color.white, 2f);
        }

        // 눕히기 전의 네모. 가운데만 화면 자리다.
        private Rect Area(in Layer layer) => new Rect(Vector2.zero, layer.Size * scale) { center = ToScreen(layer.Center) };

        private Rect Box(in Layer layer)
        {
            float angle = (layer.Angle + (turned ? 90f : 0f)) * Mathf.Deg2Rad, cos = Mathf.Abs(Mathf.Cos(angle)), sin = Mathf.Abs(Mathf.Sin(angle));
            Vector2 size = layer.Size * scale;
            return new Rect(0f, 0f, size.x * cos + size.y * sin, size.x * sin + size.y * cos) { center = ToScreen(layer.Center) };
        }

        /// <summary>마우스 아래 맨 위 그림의 임자. 없으면 null.</summary>
        public string Hit(Vector2 mouse)
        {
            string owner = null;
            float best = float.MinValue;
            foreach (Layer layer in layers)
                if (!layer.Before && layer.Order >= best && Box(in layer).Contains(mouse)) { best = layer.Order; owner = layer.Owner; }
            return owner;
        }

        /// <summary>점 하나. 끌면 at이 새 자리(m)로 바뀐다. 이름표는 서로 겹치지 않는 쪽에 놓는다.</summary>
        public ToolHandleResult Point(Rect view, ref Vector2 at, string label, bool on, bool movable, Vector2 shift = default, string tip = null)
        {
            Vector2 screen = ToScreen(at) + shift;
            ToolTagSide side = ToolTagSide.None;
            float reach = 0f;
            if (!string.IsNullOrEmpty(label) && Event.current.type == EventType.Repaint) side = Place(view, screen, label, out reach);
            ToolHandleResult result = ToolHandles.Point(view, ref screen, label, on, movable, side, reach, 22f, tip);
            if (result == ToolHandleResult.Dragged) at = ToWorld(screen - shift);
            return result;
        }

        private ToolTagSide Place(Rect view, Vector2 at, string label, out float reach)
        {
            float wide = ToolSkin.Width(label) + 16f;
            ToolTagSide first, second;
            if (turned) { first = at.y > view.center.y + 2f ? ToolTagSide.Down : ToolTagSide.Up; second = first == ToolTagSide.Up ? ToolTagSide.Down : ToolTagSide.Up; }
            else { first = at.x < view.center.x - 2f ? ToolTagSide.Left : ToolTagSide.Right; second = at.y > view.center.y ? ToolTagSide.Down : ToolTagSide.Up; }
            foreach (float step in ReachArray)
            {
                reach = turned ? Mathf.Max(28f, step) : step;
                if (Free(view, at, first, wide, reach)) return first;
                if (Free(view, at, second, wide, reach)) return second;
            }
            reach = ReachArray[1];
            return first;
        }

        private bool Free(Rect view, Vector2 at, ToolTagSide side, float wide, float reach)
        {
            float away = 14f + Mathf.Max(reach, 10f);
            Vector2 center = side == ToolTagSide.Left ? new Vector2(at.x - away - wide * .5f, at.y) : side == ToolTagSide.Right ? new Vector2(at.x + away + wide * .5f, at.y)
                : side == ToolTagSide.Up ? new Vector2(at.x, at.y - away - 11f) : new Vector2(at.x, at.y + away + 11f);
            var rect = new Rect(0f, 0f, wide, 22f) { center = center };
            if (rect.x < view.x || rect.xMax > view.xMax || rect.y < view.y + 40f || rect.yMax > view.yMax - 34f) return false;
            foreach (Rect tag in tags) if (tag.Overlaps(rect)) return false;
            foreach (Vector2 point in points)
            {
                Vector2 other = ToScreen(point);
                if ((other - at).sqrMagnitude > 4f && new Rect(other.x - 11f, other.y - 11f, 22f, 22f).Overlaps(rect)) return false;
            }
            tags.Add(rect);
            return true;
        }
    }
}
