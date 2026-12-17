using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace ControlGroups
{
    // 선택 격자(SelectionGrid) 패널 맨 아래 한 줄에 허가 구역·식량·복장·약물·독서 정책 칸을 그린다(한 명·여러 명 모두).
    // 검사 창 안에는 그리지 않는다(2026-12-17). 격자 쪽에서 Prepare() → 레이아웃 → DrawStrip() 순으로 부른다
    public static class MultiSelectSection
    {
        // OnGUI 는 매 프레임이라 목록을 재사용한다
        static readonly List<Pawn> areaTargets = new List<Pawn>();
        static readonly List<Pawn> foodTargets = new List<Pawn>();
        static readonly List<Pawn> outfitTargets = new List<Pawn>();

        // 격자 패널 맨 아래에 가로 한 줄로 작게(Tiny) 늘어놓는다(한 명·여러 명 같은 모양, 2026-12-17 사용자 "그룹창 밑에 작게 딱 한 줄").
        // 순서 고정: 허가 구역 → 식량 → 복장 (약물·독서는 2026-12-17 사용자 "필요없을듯"으로 뺌), 대상 없는 칸은 빼고 남은 칸이 폭을 나눠 가짐
        public const float StripHeight = 20f;
        const float CellGap = 3f;

        // RimHUD 선택 칸(SelectorWidget)과 같은 모양: 단색 칸 + 흰 글씨 "이름: 값", 마우스 올리면 테두리.
        // 바탕은 RimHUD 기본 Theme.SelectorBackgroundColor, 허가 구역은 그 구역 색(RimHUD AreaSelector 와 같음)
        static readonly Color SelectorBack = new Color(0.31f, 0.32f, 0.33f);

        // 선택에서 대상을 모으고 줄 수를 돌려준다(0 이면 열 없음). 격자가 레이아웃 전에 부른다
        public static int Prepare()
        {
            areaTargets.Clear();
            foodTargets.Clear();
            outfitTargets.Clear();
            Selector sel = Find.Selector;
            if (sel == null || sel.NumSelected < 1) return 0;
            List<object> selected = sel.SelectedObjects;
            for (int i = 0; i < selected.Count; i++)
            {
                if (!(selected[i] is Pawn p)) continue;
                if (IsAreaTarget(p)) areaTargets.Add(p);
                if (IsFoodTarget(p)) foodTargets.Add(p);
                if (IsOutfitTarget(p)) outfitTargets.Add(p);
            }
            return (areaTargets.Count > 0 ? 1 : 0) + (foodTargets.Count > 0 ? 1 : 0) + (outfitTargets.Count > 0 ? 1 : 0);
        }

        // Prepare 뒤에 부른다. 칸 버튼이 MouseDown 을 먼저 써서 격자 드래그로 새지 않는다
        public static void DrawStrip(Rect strip, int count)
        {
            if (count <= 0) return;
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Text.Font = GameFont.Tiny;
            float w = (strip.width - CellGap * (count - 1)) / count;
            float x = strip.x;
            Rect Next() { Rect r = new Rect(x, strip.y, w, strip.height); x += w + CellGap; return r; }
            if (areaTargets.Count > 0)
            {
                Area common = CommonArea(out bool same);
                DrawSelector(Next(), "CG_AreaLabel", AreaText(),
                    same && common != null ? common.Color : SelectorBack, AreaMenu,
                    () => { if (same && common != null) common.MarkForDraw(); });
            }
            if (foodTargets.Count > 0) DrawSelector(Next(), "CG_FoodLabel", FoodText(), SelectorBack, FoodMenu, null);
            if (outfitTargets.Count > 0) DrawSelector(Next(), "CG_OutfitLabel", OutfitText(), SelectorBack, OutfitMenu, null);
            Text.Font = prevFont;
            Text.Anchor = prevAnchor;
        }

        // RimHUD SelectorWidget.Draw 와 같은 순서: 단색 칸 → 안쪽 4 여백에 글씨 → 마우스 올리면 1 바깥 테두리·hover 동작 → 투명 버튼
        static void DrawSelector(Rect rect, string labelKey, string value, Color back, System.Action onClick, System.Action onHover)
        {
            Widgets.DrawBoxSolid(rect, back);
            Rect textRect = rect.ContractedBy(4f, 0f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Color prev = GUI.color;
            GUI.color = Color.white;
            Widgets.Label(textRect, (labelKey.Translate() + ": " + value).Truncate(textRect.width));
            GUI.color = prev;
            Text.Anchor = TextAnchor.UpperLeft;
            if (Mouse.IsOver(rect))
            {
                Widgets.DrawBox(rect.ExpandedBy(1f), 1);
                onHover?.Invoke();
            }
            if (Widgets.ButtonInvisible(rect))
                onClick();
        }

        // 첫 폰 맵의 대상들이 모두 같은 허가 구역이면 그 구역(제한 없음이면 null), same=false 면 섞임
        static Area CommonArea(out bool same)
        {
            Map map = areaTargets[0].MapHeld;
            Area cur = areaTargets[0].playerSettings.AreaRestrictionInPawnCurrentMap;
            same = true;
            for (int i = 1; i < areaTargets.Count; i++)
            {
                Pawn p = areaTargets[i];
                if (p.MapHeld == map && p.playerSettings.AreaRestrictionInPawnCurrentMap != cur) { same = false; break; }
            }
            return cur;
        }

        // 바닐라 배정 탭 열(PawnColumnWorker_AllowedArea)과 같은 조건
        static bool IsAreaTarget(Pawn p)
        {
            return p.Faction == Faction.OfPlayer
                && p.playerSettings != null
                && p.playerSettings.SupportsAllowedAreas
                && (!p.IsMutant || p.mutant.Def.respectsAllowedArea)
                && (!p.RaceProps.IsMechanoid || p.GetOverseer() != null);
        }

        // 바닐라 PawnColumnWorker_FoodRestriction 은 foodRestriction != null 만 보지만, 정책을 못 바꾸는 대상(Configurable 아님)은 뺀다
        internal static bool IsFoodTarget(Pawn p)
        {
            return p.foodRestriction != null && p.foodRestriction.Configurable && p.foodRestriction.CurrentFoodPolicy != null;
        }

        // 구역은 맵 소속이라 첫 폰과 같은 맵의 폰만 비교·적용한다
        static string AreaText()
        {
            Map map = areaTargets[0].MapHeld;
            Area cur = areaTargets[0].playerSettings.AreaRestrictionInPawnCurrentMap;
            for (int i = 1; i < areaTargets.Count; i++)
            {
                Pawn p = areaTargets[i];
                if (p.MapHeld == map && p.playerSettings.AreaRestrictionInPawnCurrentMap != cur)
                    return "CG_Multiple".Translate();
            }
            return AreaUtility.AreaAllowedLabel_Area(cur);
        }

        static void AreaMenu()
        {
            Map map = areaTargets[0].MapHeld;
            if (map == null) return;
            // 클릭 시점에만 복사 — 메뉴가 열린 뒤 선택이 바뀌어도 열 때의 대상에 건다
            List<Pawn> here = new List<Pawn>();
            foreach (Pawn p in areaTargets) if (p.MapHeld == map) here.Add(p);

            List<FloatMenuOption> opts = new List<FloatMenuOption>
            {
                new FloatMenuOption("NoAreaAllowed".Translate(), () => SetArea(here, null))
            };
            bool ae = LookupAE();
            // 바닐라 AreaAllowedGUI.DoAllowedAreaSelectors 와 같은 목록.
            // Area Exclusion 이 켜져 있으면 Shift+클릭 = 그 구역을 제외 구역으로 추가/해제(허가 구역은 그대로). 메뉴 길이는 안내 한 줄만 늘어난다
            foreach (Area a in map.areaManager.AllAreas)
            {
                if (!a.AssignableAsAllowed()) continue;
                Area area = a;
                string label = area.Label;
                // 칸 색 표시(2026-12-17): AE 구역 칸과 같은 모양 — 구역 색, 전원 제외면 어둡게+빨간 사선·테두리, 일부 제외면 빨간 테두리
                int state = 0; // 0 제외 없음, 1 일부, 2 전원
                if (ae)
                {
                    ExclusionState(here, area, out bool any, out bool all, out bool some);
                    if (any && all) { label += "CG_ExcludedSuffix".Translate(); state = 2; }
                    else if (some) { label += "CG_PartlyExcludedSuffix".Translate(); state = 1; }
                }
                int st = state;
                opts.Add(new FloatMenuOption(label, () =>
                {
                    if (ae && Event.current != null && Event.current.shift) ToggleExclusion(here, area);
                    else SetArea(here, area);
                }, MenuOptionPriority.Default, _ => area.MarkForDraw(), null, ChipWidth, r => { DrawChip(r, area, st); return false; }));
            }
            if (ae)
            {
                if (AnyExcluded(map, here))
                    opts.Add(new FloatMenuOption("CG_ClearExclusions".Translate(), () =>
                    {
                        foreach (Pawn p in here) if (p.playerSettings != null) aeClearAll(p);
                    }));
                opts.Add(new FloatMenuOption("CG_ShiftExcludeHint".Translate(), null)); // action null = 회색 안내 줄
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        const float ChipWidth = 30f;
        static readonly Color ExcludedShade = new Color(0f, 0f, 0f, 0.55f);
        static readonly Color ExcludedLine = new Color(0.95f, 0.25f, 0.2f);

        static void DrawChip(Rect r, Area area, int state)
        {
            Rect c = new Rect(r.x + 4f, r.center.y - 9f, ChipWidth - 8f, 18f);
            GUI.DrawTexture(c, area.ColorTexture);
            if (state == 2)
            {
                Widgets.DrawBoxSolid(c, ExcludedShade);
                Widgets.DrawLine(new Vector2(c.x, c.yMax), new Vector2(c.xMax, c.y), ExcludedLine, 2f);
            }
            if (state > 0)
            {
                GUI.color = ExcludedLine;
                Widgets.DrawBox(c, state == 2 ? 2 : 1);
                GUI.color = Color.white;
            }
        }

        // Area Exclusion 연동 — 각자의 허가 구역·기존 제외는 그대로 두고 이 구역만 더하거나 뺀다.
        // CG 는 AE 에 의존하지 않으므로 리플렉션으로 부른다(없으면 Shift 동작·표시 없음).
        static bool aeLooked;
        static System.Func<Pawn, Area, bool> aeIsExcluded;
        static System.Action<Pawn, Area, bool> aeSetExcluded;
        static System.Func<Pawn, bool> aeClearAll;

        static bool LookupAE()
        {
            if (!aeLooked)
            {
                aeLooked = true;
                System.Type t = AccessTools.TypeByName("AreaExclusion.Exclusions");
                if (t != null)
                {
                    var mi = AccessTools.Method(t, "IsExcluded", new[] { typeof(Pawn), typeof(Area) });
                    var ms = AccessTools.Method(t, "SetExcluded", new[] { typeof(Pawn), typeof(Area), typeof(bool) });
                    var mc = AccessTools.Method(t, "ClearAll", new[] { typeof(Pawn) });
                    if (mi != null && ms != null && mc != null)
                    {
                        aeIsExcluded = (System.Func<Pawn, Area, bool>)System.Delegate.CreateDelegate(typeof(System.Func<Pawn, Area, bool>), mi);
                        aeSetExcluded = (System.Action<Pawn, Area, bool>)System.Delegate.CreateDelegate(typeof(System.Action<Pawn, Area, bool>), ms);
                        aeClearAll = (System.Func<Pawn, bool>)System.Delegate.CreateDelegate(typeof(System.Func<Pawn, bool>), mc);
                    }
                }
            }
            return aeSetExcluded != null;
        }

        // 이 구역을 허가 구역으로 쓰는 폰은 제외할 수 없다(AE 와 같은 규칙) → 그 폰은 빼고 본다.
        // any = 제외 가능한 폰이 있음, all = 그 전원이 이미 제외 중, some = 일부만 제외 중
        static void ExclusionState(List<Pawn> here, Area area, out bool any, out bool all, out bool some)
        {
            any = false; all = true; some = false;
            foreach (Pawn p in here)
            {
                if (p.playerSettings == null || p.playerSettings.AreaRestrictionInPawnCurrentMap == area) continue;
                any = true;
                if (aeIsExcluded(p, area)) some = true; else all = false;
            }
        }

        // 전원 제외 중이면 해제, 아니면 전원 제외
        static void ToggleExclusion(List<Pawn> here, Area area)
        {
            ExclusionState(here, area, out bool any, out bool all, out _);
            if (!any) return;
            bool exclude = !all;
            foreach (Pawn p in here)
            {
                if (p.playerSettings == null || p.MapHeld != area.Map) continue;
                if (exclude && p.playerSettings.AreaRestrictionInPawnCurrentMap == area) continue;
                aeSetExcluded(p, area, exclude);
            }
        }

        static bool AnyExcluded(Map map, List<Pawn> here)
        {
            foreach (Pawn p in here)
                foreach (Area a in map.areaManager.AllAreas)
                    if (a.AssignableAsAllowed() && aeIsExcluded(p, a)) return true;
            return false;
        }

        static void SetArea(List<Pawn> pawns, Area area)
        {
            foreach (Pawn p in pawns)
            {
                if (p.playerSettings == null) continue;
                if (area != null && p.MapHeld != area.Map) continue;
                // 바닐라 배정 탭과 같은 세터 — 다른 모드(AreaExclusion)가 이 세터에 걸려 있다
                p.playerSettings.AreaRestrictionInPawnCurrentMap = area;
            }
        }

        static string FoodText()
        {
            FoodPolicy cur = foodTargets[0].foodRestriction.CurrentFoodPolicy;
            for (int i = 1; i < foodTargets.Count; i++)
                if (foodTargets[i].foodRestriction.CurrentFoodPolicy != cur)
                    return "CG_Multiple".Translate();
            return cur.label;
        }

        static void FoodMenu()
        {
            List<Pawn> targets = new List<Pawn>(foodTargets);
            List<FloatMenuOption> opts = new List<FloatMenuOption>();
            foreach (FoodPolicy policy in Current.Game.foodRestrictionDatabase.AllFoodRestrictions)
            {
                FoodPolicy fp = policy;
                opts.Add(new FloatMenuOption(fp.label, () =>
                {
                    foreach (Pawn p in targets)
                        if (p.foodRestriction != null && p.foodRestriction.Configurable)
                            p.foodRestriction.CurrentFoodPolicy = fp;
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // 바닐라 PawnColumnWorker_Outfit: pawn.outfits != null 이고, 퀘스트 체류자(IsQuestLodger)는 "변경 불가"라 뺀다
        // 복장·약물·독서 트래커는 손님·적 폰에도 있어, 섞어 골랐을 때 남의 정책을 바꾸지 않게 우리 소속만
        internal static bool IsOutfitTarget(Pawn p)
        {
            return p.Faction == Faction.OfPlayer && p.outfits != null && p.outfits.CurrentApparelPolicy != null && !p.IsQuestLodger();
        }

        // 바닐라 PawnColumnWorker_DrugPolicy: pawn.drugs != null (DoAssignDrugPolicyButtons 는 CurrentPolicy == null, 즉 정책 비활성 변이체도 그리지 않는다)
        internal static bool IsDrugTarget(Pawn p)
        {
            return p.Faction == Faction.OfPlayer && p.drugs != null && p.drugs.CurrentPolicy != null;
        }

        // 바닐라 PawnColumnWorker_Reading: pawn.reading != null (CurrentPolicy null 은 위와 같은 변이체 경우)
        internal static bool IsReadingTarget(Pawn p)
        {
            return p.Faction == Faction.OfPlayer && p.reading != null && p.reading.CurrentPolicy != null;
        }

        static string OutfitText()
        {
            ApparelPolicy cur = outfitTargets[0].outfits.CurrentApparelPolicy;
            for (int i = 1; i < outfitTargets.Count; i++)
                if (outfitTargets[i].outfits.CurrentApparelPolicy != cur)
                    return "CG_Multiple".Translate();
            return cur.label;
        }

        static void OutfitMenu()
        {
            List<Pawn> targets = new List<Pawn>(outfitTargets);
            List<FloatMenuOption> opts = new List<FloatMenuOption>();
            foreach (ApparelPolicy policy in Current.Game.outfitDatabase.AllOutfits)
            {
                ApparelPolicy ap = policy;
                opts.Add(new FloatMenuOption(ap.label, () =>
                {
                    foreach (Pawn p in targets)
                        if (p.outfits != null && !p.IsQuestLodger())
                            p.outfits.CurrentApparelPolicy = ap;
                }));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

    }
}
