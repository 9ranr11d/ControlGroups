using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ControlGroups
{
    // 정책(Assign) 탭에서 여러 정착민을 골라 한 명의 정책 변경을 선택 전원에 적용한다.
    // 선택 행 강조는 바닐라 PawnTable.PawnTableOnGUI 가 이미 한다(IsSelected 인 행에 DrawHighlight 0.6) — 따로 패치하지 않는다.
    public static class AssignTabMulti
    {
        static readonly System.Reflection.FieldInfo tableDefField = AccessTools.Field(typeof(PawnTable), "def");

        // 마지막으로 Ctrl/Cmd/Shift 클릭한 폰 (범위 선택의 기준)
        static Pawn lastClicked;

        // 폰별 8개 값 스냅숏 (Dictionary<Pawn, int[]>). 값은 정책 id/enum/개수/목록 순번 정수로 비교한다
        const int Slots = 8; // 0 복장, 1 식량, 2 약물, 3 독서, 4 반격, 5 치료, 6 소지 약 개수, 7 소지 약 종류(그룹 thingDefs 순번)
        const int None = int.MinValue; // 해당 칸이 없는 폰
        static readonly Dictionary<Pawn, int[]> snapshot = new Dictionary<Pawn, int[]>();
        static readonly List<Pawn> selectedPawns = new List<Pawn>();
        static readonly HashSet<Pawn> lastSelectedSet = new HashSet<Pawn>();
        static bool snapshotValid;
        static int lastFrame = -100;
        static readonly System.Reflection.FieldInfo windowTableField = AccessTools.Field(typeof(MainTabWindow_PawnTable), "table");
        static readonly List<int[]> curBufs = new List<int[]>();

        internal static bool IsAssignTable(PawnTable table)
        {
            return table != null && tableDefField != null && tableDefField.GetValue(table) == PawnTableDefOf.Assign;
        }

        internal static bool ModifierDown()
        {
            Event e = Event.current;
            return e != null && (e.control || e.command);
        }

        // 캐러밴·다른 맵 폰은 선택하지 않는다(세계 폰 선택 오류·맵 전환 방지)
        static bool CanSelectHere(Pawn p)
        {
            return p.Spawned && p.Map == Find.CurrentMap;
        }

        // ---- 행 선택 ----
        // 드래그 상태: 왼버튼을 누른 행(dragStart)부터 현재 행(dragCurrent)까지 범위 선택
        static Pawn dragStart;
        static bool dragShift, dragging;
        static int dragCurrent = -1;
        static readonly HashSet<Pawn> dragBase = new HashSet<Pawn>();

        static void ClearDrag()
        {
            dragStart = null;
            dragging = false;
            dragCurrent = -1;
            dragBase.Clear();
        }

        static bool OverRowY(Rect rect)
        {
            float y = Event.current.mousePosition.y;
            return y >= rect.y && y < rect.yMax;
        }

        // 시작 행~현재 행 범위 ∪ (Shift 면 시작 때 선택돼 있던 표 행 폰)을 선택으로 맞춘다. 표 밖 선택은 건드리지 않는다
        static void ApplyDragRange(List<Pawn> rows, int cur)
        {
            int a = rows.IndexOf(dragStart);
            if (a < 0 || cur < 0) return;
            int lo = System.Math.Min(a, cur), hi = System.Math.Max(a, cur);
            Selector sel = Find.Selector;
            for (int i = 0; i < rows.Count; i++)
            {
                Pawn p = rows[i];
                bool want = (i >= lo && i <= hi) || dragBase.Contains(p);
                bool selected = sel.IsSelected(p);
                if (want && !selected) { if (CanSelectHere(p)) sel.Select(p, playSound: false, forceDesignatorDeselect: false); }
                else if (!want && selected) sel.Deselect(p);
            }
        }

        static void ShiftRangeClick(Pawn pawn, List<Pawn> list)
        {
            Selector sel = Find.Selector;
            if (lastClicked != null && lastClicked != pawn)
            {
                int a = list.IndexOf(lastClicked), b = list.IndexOf(pawn);
                if (a >= 0 && b >= 0)
                {
                    int lo = System.Math.Min(a, b), hi = System.Math.Max(a, b);
                    for (int i = lo; i <= hi; i++)
                        if (CanSelectHere(list[i]) && !sel.IsSelected(list[i])) sel.Select(list[i], playSound: false, forceDesignatorDeselect: false);
                    return;
                }
            }
            if (CanSelectHere(pawn) && !sel.IsSelected(pawn)) sel.Select(pawn, playSound: false, forceDesignatorDeselect: false);
        }

        internal static bool HandleLabelClick(Rect rect, Pawn pawn, PawnTable table)
        {
            Event e = Event.current;
            if (e == null) return false;

            // 버튼이 이미 떼어졌는데 상태가 남았으면(표 밖에서 뗌, 창 밖 등) 정리. MouseUp 이벤트 프레임엔 Input 도 false 라 제외
            if (dragStart != null && e.type != EventType.MouseUp && !Input.GetMouseButton(0)) ClearDrag();

            // 드래그 진행: 마우스 y 가 이 행에 들어 있으면 현재 행 갱신
            if (dragStart != null && (e.type == EventType.MouseDrag || e.type == EventType.Repaint) && OverRowY(rect))
            {
                List<Pawn> rows = table.PawnsListForReading;
                int idx = rows.IndexOf(pawn);
                if (idx >= 0 && (idx != dragCurrent || !dragging) && (dragging || pawn != dragStart))
                {
                    if (!dragging) { dragging = true; lastClicked = dragStart; }
                    dragCurrent = idx;
                    ApplyDragRange(rows, idx);
                }
                return false;
            }

            if (e.type == EventType.MouseUp && e.button == 0 && dragStart != null)
            {
                if (!dragging && pawn == dragStart && OverRowY(rect))
                {
                    // 같은 행에서 눌렀다 뗌: 바닐라 클릭 / Shift 범위 클릭
                    if (dragShift)
                    {
                        ShiftRangeClick(pawn, table.PawnsListForReading);
                        lastClicked = pawn;
                    }
                    else
                    {
                        CameraJumper.TryJumpAndSelect(pawn);
                        if (Current.ProgramState == ProgramState.Playing) Find.MainTabsRoot.EscapeCurrentTab(playSound: false);
                    }
                    ClearDrag();
                    e.Use();
                    return true;
                }
                if (dragging) { ClearDrag(); e.Use(); return true; }
                return false;
            }

            if (e.type != EventType.MouseDown || e.button != 0 || !Mouse.IsOver(rect)) return false;
            bool ctrl = e.control || e.command;
            bool shift = e.shift;

            if (ctrl && !shift)
            {
                if (CanSelectHere(pawn))
                {
                    Selector sel = Find.Selector;
                    if (sel.IsSelected(pawn)) sel.Deselect(pawn);
                    else sel.Select(pawn, playSound: false, forceDesignatorDeselect: false);
                }
                lastClicked = pawn;
                e.Use();
                return true;
            }

            // 조합키 없음 또는 Shift: 드래그 시작점 기록
            ClearDrag();
            dragStart = pawn;
            dragShift = shift;
            if (shift)
                foreach (Pawn p in table.PawnsListForReading)
                    if (Find.Selector.IsSelected(p)) dragBase.Add(p);
            e.Use();
            return true;
        }

        // ---- 변화 감지 ----
        static void ReadSnapshot(Pawn p, int[] v)
        {
            v[0] = Pane.IsOutfitTarget(p) ? p.outfits.CurrentApparelPolicy.id : None;
            v[1] = Pane.IsFoodTarget(p) ? p.foodRestriction.CurrentFoodPolicy.id : None;
            v[2] = Pane.IsDrugTarget(p) ? p.drugs.CurrentPolicy.id : None;
            v[3] = Pane.IsReadingTarget(p) ? p.reading.CurrentPolicy.id : None;
            v[4] = IsHostilityTarget(p) ? (int)p.playerSettings.hostilityResponse : None;
            v[5] = IsMedicalTarget(p) ? (int)p.playerSettings.medCare : None;
            // 바닐라 Carry(소지) 칸: inventoryStock 이 있으면 그림
            InventoryStockGroupDef med = InventoryStockGroupDefOf.Medicine;
            v[6] = p.inventoryStock != null ? p.inventoryStock.GetDesiredCountForGroup(med) : None;
            v[7] = p.inventoryStock != null ? med.thingDefs.IndexOf(p.inventoryStock.GetDesiredThingForGroup(med)) : None;
        }

        // 바닐라 HostilityResponse 칸: Humanlike 이면 그림. 표시 조건과 설정 가능 조건을 함께 본다
        static bool IsHostilityTarget(Pawn p)
        {
            return p.RaceProps.Humanlike && p.playerSettings != null && p.playerSettings.UsesConfigurableHostilityResponse;
        }

        // 바닐라 MedicalCare 칸은 조건 없이 그린다(playerSettings 만 있으면 됨)
        static bool IsMedicalTarget(Pawn p)
        {
            return p.playerSettings != null;
        }

        static void Apply(Pawn p, int slot, int value)
        {
            switch (slot)
            {
                case 0:
                    foreach (ApparelPolicy o in Current.Game.outfitDatabase.AllOutfits)
                        if (o.id == value) { p.outfits.CurrentApparelPolicy = o; break; }
                    break;
                case 1:
                    foreach (FoodPolicy f in Current.Game.foodRestrictionDatabase.AllFoodRestrictions)
                        if (f.id == value) { p.foodRestriction.CurrentFoodPolicy = f; break; }
                    break;
                case 2:
                    foreach (DrugPolicy d in Current.Game.drugPolicyDatabase.AllPolicies)
                        if (d.id == value) { p.drugs.CurrentPolicy = d; break; }
                    break;
                case 3:
                    foreach (ReadingPolicy r in Current.Game.readingPolicyDatabase.AllReadingPolicies)
                        if (r.id == value) { p.reading.CurrentPolicy = r; break; }
                    break;
                case 4:
                    var mode = (HostilityResponseMode)value;
                    // 바닐라 메뉴도 폭력 불능 폰에겐 '공격'을 주지 않는다
                    if (mode == HostilityResponseMode.Attack && p.WorkTagIsDisabled(WorkTags.Violent)) break;
                    p.playerSettings.hostilityResponse = mode;
                    break;
                case 5:
                    p.playerSettings.medCare = (MedicalCareCategory)value;
                    break;
                case 6:
                    p.inventoryStock.SetCountForGroup(InventoryStockGroupDefOf.Medicine, value);
                    break;
                case 7:
                    List<ThingDef> defs = InventoryStockGroupDefOf.Medicine.thingDefs;
                    if (value >= 0 && value < defs.Count) p.inventoryStock.SetThingForGroup(InventoryStockGroupDefOf.Medicine, defs[value]);
                    break;
            }
        }

        // 선택된 폰 중 Assign 표에 실제로 있는 폰만 (동물·메카·아기 등 제외). 표를 못 읽으면 사람형 비아기로 폴백
        static void CollectSelected(MainTabWindow_PawnTable window)
        {
            selectedPawns.Clear();
            List<Pawn> rows = (windowTableField?.GetValue(window) as PawnTable)?.PawnsListForReading;
            foreach (object o in Find.Selector.SelectedObjects)
            {
                if (!(o is Pawn p) || p.Faction != Faction.OfPlayer) continue;
                if (rows != null ? rows.Contains(p) : (p.RaceProps.Humanlike && !p.DevelopmentalStage.Baby()))
                    selectedPawns.Add(p);
            }
        }

        // 매 프레임(Repaint 에서만) 호출. 선택 집합이 바뀌었거나 탭을 (다시) 열었으면 스냅숏만 다시 잡는다
        internal static void Tick(MainTabWindow_PawnTable window)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            CollectSelected(window);

            // 직전 호출이 바로 전 프레임(또는 같은 프레임)이 아니면 탭이 닫혔다 다시 열린 것
            int frame = Time.frameCount;
            bool reopened = frame - lastFrame > 1;
            lastFrame = frame;

            bool sameSet = snapshotValid && !reopened && selectedPawns.Count == lastSelectedSet.Count;
            if (sameSet)
                foreach (Pawn p in selectedPawns)
                    if (!lastSelectedSet.Contains(p)) { sameSet = false; break; }

            if (selectedPawns.Count < 2 || !sameSet)
            {
                Rebuild();
                return;
            }

            // 폰당 한 번만 읽어 재사용 버퍼에 담는다
            while (curBufs.Count < selectedPawns.Count) curBufs.Add(new int[Slots]);
            for (int i = 0; i < selectedPawns.Count; i++) ReadSnapshot(selectedPawns[i], curBufs[i]);

            bool applied = false;
            for (int slot = 0; slot < Slots; slot++)
            {
                int newValue = None;
                bool changed = false, conflict = false;
                for (int i = 0; i < selectedPawns.Count; i++)
                {
                    int old = snapshot[selectedPawns[i]][slot], cur = curBufs[i][slot];
                    // 값 없음 <-> 값 은 자격 변화이므로 변경으로 치지 않는다
                    if (old == None || cur == None || cur == old) continue;
                    if (changed && cur != newValue) conflict = true;
                    changed = true;
                    newValue = cur;
                }
                if (!changed || conflict) continue;
                for (int i = 0; i < selectedPawns.Count; i++)
                {
                    int cur = curBufs[i][slot];
                    if (cur == None || cur == newValue) continue;
                    Apply(selectedPawns[i], slot, newValue);
                    applied = true;
                }
            }
            if (applied)
                for (int i = 0; i < selectedPawns.Count; i++) ReadSnapshot(selectedPawns[i], curBufs[i]);
            // 스냅숏 갱신 (기존 배열에 복사)
            for (int i = 0; i < selectedPawns.Count; i++)
                System.Array.Copy(curBufs[i], snapshot[selectedPawns[i]], Slots);
        }

        static void Rebuild()
        {
            snapshot.Clear();
            lastSelectedSet.Clear();
            foreach (Pawn p in selectedPawns)
            {
                var v = new int[Slots];
                ReadSnapshot(p, v);
                snapshot[p] = v;
                lastSelectedSet.Add(p);
            }
            snapshotValid = true;
        }

        // assign 이 아니면(작업·일정·동물 등 다른 정착민 목록 탭) 행 선택만 되므로 "선택 n명"만 보여 준다.
        // 그 탭들의 구역 버튼은 Area Exclusion 이 선택 전원에 적용한다(둘 다 켜져 있을 때).
        internal static void DrawHint(Rect rect, MainTabWindow_PawnTable window, bool assign)
        {
            if (!assign) CollectSelected(window);
            int n = selectedPawns.Count; // assign 이면 Tick 이 채운 같은 목록
            string text = n >= 2
                ? (assign ? "CG_AssignMultiActive" : "CG_TableMultiActive").Translate(n).ToString()
                : "CG_AssignMultiHint".Translate().ToString();
            GameFont f = Text.Font; TextAnchor a = Text.Anchor;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = n >= 2 ? Color.yellow : new Color(1f, 1f, 1f, 0.75f);
            Widgets.Label(new Rect(rect.x + 4f, rect.yMax - 24f, rect.width - 8f, 20f), text);
            GUI.color = Color.white;
            Text.Anchor = a; Text.Font = f;
        }

        // MultiSelectPane 의 Patch_InspectPaneOnGUI 가 조건 함수를 갖고 있다
        static class Pane
        {
            public static bool IsOutfitTarget(Pawn p) => Patch_InspectPaneOnGUI.IsOutfitTarget(p);
            public static bool IsFoodTarget(Pawn p) => Patch_InspectPaneOnGUI.IsFoodTarget(p);
            public static bool IsDrugTarget(Pawn p) => Patch_InspectPaneOnGUI.IsDrugTarget(p);
            public static bool IsReadingTarget(Pawn p) => Patch_InspectPaneOnGUI.IsReadingTarget(p);
        }
    }

    // 이름 칸: Ctrl/Cmd+클릭 = 선택 토글, Shift+클릭 = 범위 선택, 드래그 = 범위 선택. 바닐라 ButtonInvisible 보다 먼저 이벤트를 소비한다.
    // 정책 탭만이 아니라 모든 정착민 목록 표(작업·일정·동물·메카 등)에서 쓴다 — 선택은 표와 무관한 게임 선택이라 그대로 통한다.
    [HarmonyPatch(typeof(PawnColumnWorker_Label), nameof(PawnColumnWorker_Label.DoCell), new[] { typeof(Rect), typeof(Pawn), typeof(PawnTable) })]
    public static class Patch_Label_DoCell
    {
        public static void Prefix(Rect rect, Pawn pawn, PawnTable table)
        {
            if (table == null) return;
            AssignTabMulti.HandleLabelClick(rect, pawn, table);
        }
    }

    // 매 프레임 변화 감지 + 안내 줄
    [HarmonyPatch(typeof(MainTabWindow_PawnTable), nameof(MainTabWindow_PawnTable.DoWindowContents), new[] { typeof(Rect) })]
    public static class Patch_PawnTable_DoWindowContents
    {
        public static void Prefix(MainTabWindow_PawnTable __instance, Rect rect)
        {
            bool assign = __instance is MainTabWindow_Assign;
            if (assign) AssignTabMulti.Tick(__instance); // 정책 값 일괄 적용은 정책 탭만
            if (Event.current.type == EventType.Repaint) AssignTabMulti.DrawHint(rect, __instance, assign);
        }
    }
}
