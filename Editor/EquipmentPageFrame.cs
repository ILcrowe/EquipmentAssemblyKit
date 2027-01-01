using System;
using System.Collections.Generic;
using EditorToolKit;
using UnityEditor;
using UnityEngine;

namespace lLCroweTool.EquipmentAssemblyKit.EditorOnly
{
    /// <summary>
    /// 창 전체를 나누어 쓰는 페이지. 탭은 창이 아니라 페이지의 왼쪽 칸 맨 위에 그려진다(<see cref="EquipmentPageFrame.Begin"/>).
    /// 구현하지 않은 페이지는 예전처럼 탭 아래에서 Draw()가 불린다.
    /// </summary>
    public interface IEquipmentProjectLayoutPage : IEquipmentProjectPage
    {
        void Draw(Rect area, EquipmentPageFrame frame);
        void IEquipmentProjectPage.Draw() { }
    }

    /// <summary>
    /// 조립 페이지들이 함께 쓰는 틀. 왼쪽 목록, 가운데 미리보기와 아래 띠, 오른쪽 값 칸으로 나눈다.
    /// 부르는 순서: Begin → 왼쪽(Left, Actions) → Message·Strip → View → Header·Body·SaveRow → End.
    /// </summary>
    public sealed class EquipmentPageFrame
    {
        private const float Pad = 10f, StripMin = 130f;
        private readonly ToolLayout layout = new ToolLayout("EquipmentAssemblyKit.Window");
        private readonly Action<int> openTab;
        private string[] tabs = Array.Empty<string>();
        private int tab;
        private float stripHeight = EditorPrefs.GetFloat("EquipmentAssemblyKit.Window.strip", 164f);

        /// <summary>왼쪽 칸에 남은 자리. ToolLayout.CutTop으로 떼어 쓴다.</summary>
        public Rect Left;
        /// <summary>미리보기 자리.</summary>
        public Rect View;
        public Rect Header { get; private set; }
        public Rect Body { get; private set; }
        public Rect SaveRow { get; private set; }

        internal EquipmentPageFrame(Action<int> openTab) { this.openTab = openTab; }

        internal void SetTabs(string[] titles, int picked) { tabs = titles; tab = picked; }

        /// <summary>자리를 나누고 탭과 보기 나눔(완성 조합·파츠)을 그린다. 고른 보기 번호를 돌려준다.</summary>
        public int Begin(Rect area, IReadOnlyList<string> modes, int mode)
        {
            layout.Begin(area);
            Left = ToolLayout.Inset(layout.Left, Pad, Pad);
            View = layout.Middle;
            Rect right = layout.Right;
            Header = ToolLayout.CutTop(ref right, ToolPanel.HeaderHeight);
            SaveRow = ToolLayout.CutBottom(ref right, ToolPanel.SaveHeight);
            Body = right;
            DrawTabs(ref Left);
            int next = ToolButtons.Split(ToolLayout.CutTop(ref Left, ToolButtons.Height), modes, mode);
            Left.yMin += 8f;
            return next;
        }

        internal void DrawTabs(ref Rect rect)
        {
            if (tabs.Length < 2) return;
            int next = ToolButtons.Split(ToolLayout.CutTop(ref rect, ToolButtons.Height), tabs, tab);
            rect.yMin += 6f;
            if (next == tab) return;
            openTab(next);
            GUIUtility.ExitGUI();
        }

        public void End() => layout.End();

        /// <summary>왼쪽 맨 아래의 일 단추 줄. tips가 있으면 꺼진 까닭까지 보여 줄 수 있다. 누른 번호, 없으면 -1.</summary>
        public int Actions(IReadOnlyList<string> labels, int enabledFlags = -1, IReadOnlyList<string> tips = null)
        {
            Rect row = ToolLayout.CutBottom(ref Left, ToolButtons.Height);
            Left.yMax -= 8f;
            return Row(row, labels, enabledFlags, tips);
        }

        private static int Row(Rect row, IReadOnlyList<string> labels, int enabledFlags, IReadOnlyList<string> tips)
        {
            const float gap = 4f;
            float wide = (row.width - gap * (labels.Count - 1)) / labels.Count;
            int pressed = -1;
            for (int i = 0; i < labels.Count; i++)
                if (ToolButtons.Button(new Rect(row.x + (wide + gap) * i, row.y, wide, row.height), labels[i], tip: tips != null ? tips[i] : null, enabled: (enabledFlags & 1 << i) != 0)) pressed = i;
            return pressed;
        }

        /// <summary>미리보기 위쪽의 알림 한 줄. action이 있으면 오른쪽에 단추를 둔다. 눌렀으면 true.</summary>
        public bool Message(string text, ToolTone tone = ToolTone.Normal, string action = null)
        {
            if (string.IsNullOrEmpty(text)) return false;
            float side = action != null ? ToolButtons.ButtonWidth(action) + 12f : 0f, wide = View.width - 20f - side;
            float high = Mathf.Max(30f, ToolSkin.Text(wrap: true).CalcHeight(new GUIContent(text), wide) + 14f);
            Rect row = ToolLayout.CutTop(ref View, high);
            EditorGUI.DrawRect(row, ToolSkin.List);
            ToolSkin.Label(new Rect(row.x + 10f, row.y, wide, row.height), text,
                tone == ToolTone.Worse ? ToolSkin.Worse : tone == ToolTone.Better ? ToolSkin.Better : ToolSkin.Ink, wrap: true, tip: text);
            return action != null && ToolButtons.Button(new Rect(row.xMax - side + 2f, row.y + 3f, side - 12f, row.height - 6f), action);
        }

        /// <summary>미리보기 아래 띠. 위 가장자리를 끌면 높이가 바뀌고 기억된다. least는 안에 든 것이 꼭 필요로 하는 높이다.</summary>
        public Rect Strip(float least = 0f)
        {
            float most = Mathf.Max(StripMin, View.height - 140f), high = Mathf.Clamp(Mathf.Max(stripHeight, least), StripMin, most), y = View.yMax - high;
            switch (ToolHandles.Edge(new Rect(View.x, View.y, View.width, View.height - high), false, ref y))
            {
                case ToolHandleResult.Dragged: stripHeight = Mathf.Clamp(View.yMax - y, StripMin, most); break;
                case ToolHandleResult.Released: EditorPrefs.SetFloat("EquipmentAssemblyKit.Window.strip", stripHeight); break;
            }
            Rect strip = ToolLayout.CutBottom(ref View, high);
            EditorGUI.DrawRect(new Rect(strip.x, strip.y, strip.width, 1f), ToolSkin.Rule);
            return ToolLayout.Inset(strip, Pad, 8f);
        }

        /// <summary>띠의 제목 줄. 오른쪽에 단추를 붙인다. 누른 번호, 없으면 -1.</summary>
        public static int StripTitle(ref Rect strip, string title, IReadOnlyList<string> actions = null, int enabledFlags = -1)
        {
            Rect row = ToolLayout.CutTop(ref strip, 26f);
            strip.yMin += 6f;
            int pressed = -1;
            float right = row.xMax;
            for (int i = (actions?.Count ?? 0) - 1; i >= 0; i--)
            {
                float wide = ToolButtons.ButtonWidth(actions[i]);
                right -= wide;
                if (ToolButtons.Button(new Rect(right, row.y, wide, row.height), actions[i], enabled: (enabledFlags & 1 << i) != 0)) pressed = i;
                right -= 4f;
            }
            ToolSkin.Label(new Rect(row.x, row.y, Mathf.Max(0f, right - row.x - 6f), row.height), title, ToolSkin.Ink, 13, tip: title);
            return pressed;
        }

        /// <summary>미리보기 왼쪽 위의 일 단추들. x는 부를 때마다 오른쪽으로 간다.</summary>
        public static bool ViewButton(ref float x, float y, string label, string tip = null, bool enabled = true)
        {
            float wide = ToolButtons.ButtonWidth(label);
            bool pressed = ToolButtons.Button(new Rect(x, y, wide, ToolButtons.Height), label, tip: tip, enabled: enabled);
            x += wide + 4f;
            return pressed;
        }

        /// <summary>값 칸 안에서 고르는 줄: 왼쪽 이름, 오른쪽 값. 줄을 누르면 1, 오른쪽 끝의 단추(remove)는 2, 앞의 접는 단추(open)는 3.</summary>
        public static int PickRow(float width, string label, string value, bool on, int depth = 0, string remove = null, Color? ink = null, string tip = null, bool? open = null)
        {
            Rect row = GUILayoutUtility.GetRect(width, 25f, GUILayout.Width(width));
            row.height = 24f;
            row.xMin += depth * 12f;
            int pressed = 0;
            if (open.HasValue)
            {
                if (ToolButtons.Button(new Rect(row.x, row.y + 1f, 20f, 22f), open.Value ? "▾" : "▸")) pressed = 3;
                row.xMin += 23f;
            }
            if (remove != null)
            {
                if (ToolButtons.Button(new Rect(row.xMax - 22f, row.y + 1f, 22f, 22f), "×", tip: remove)) pressed = 2;
                row.width -= 26f;
            }
            if (ToolButtons.Button(row, string.Empty, on, tip)) pressed = 1;
            float name = Mathf.Min(row.width * .5f, 118f);
            ToolSkin.Label(new Rect(row.x + 8f, row.y, name - 8f, row.height), label, on ? ToolSkin.PickedInk : ink ?? ToolSkin.Dim, tip: tip ?? label);
            ToolSkin.Label(new Rect(row.x + name, row.y, row.width - name - 8f, row.height), value, on ? ToolSkin.PickedInk : ToolSkin.Ink, anchor: TextAnchor.MiddleRight, tip: tip ?? value);
            return pressed;
        }
    }

    /// <summary>그림 목록. 이름뿐 아니라 ID 같은 숨은 글로도 찾는다. Begin → Add → Draw.</summary>
    public sealed class EquipmentBrowser
    {
        private readonly ToolPictureList list = new ToolPictureList();
        private readonly List<ToolPictureGroup> groups = new List<ToolPictureGroup>();
        private string filter = string.Empty;

        public bool Finding => !string.IsNullOrWhiteSpace(filter);
        public void ClearFilter() => filter = string.Empty;
        public void Reveal(string id) => list.Reveal(id);
        public void Begin() => groups.Clear();

        /// <summary>찾는 글에 맞으면 목록에 넣는다. rare 묶음은 맨 아래 한 줄로 접힌다.</summary>
        public void Add(string group, in ToolPicture item, string hidden = null, bool rare = false)
        {
            if (Finding && !Match(item.Label) && !Match(group) && !Match(item.Id) && !Match(hidden)) return;
            ToolPictureGroup found = groups.Find(value => value.Title == group);
            if (found == null) groups.Add(found = new ToolPictureGroup { Title = group, Rare = rare && !Finding });
            found.Items.Add(item);
        }

        public string Draw(Rect rect, string picked, string empty, string hint = "이름이나 ID로 찾기")
        {
            filter = ToolButtons.Search(ToolLayout.CutTop(ref rect, 26f), filter, hint);
            rect.yMin += 6f;
            if (groups.Count == 0) ToolSkin.Label(new Rect(rect.x + 4f, rect.y, rect.width - 8f, 60f), Finding ? "찾는 것이 없습니다. 찾는 글을 지워 보세요." : empty, ToolSkin.Dim, anchor: TextAnchor.UpperLeft, wrap: true);
            return list.Draw(rect, groups, picked, false);
        }

        private bool Match(string text) => !string.IsNullOrEmpty(text) && text.Replace(" ", "").IndexOf(filter.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
