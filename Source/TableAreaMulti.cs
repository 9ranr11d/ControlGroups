using HarmonyLib;
using RimWorld;
using Verse;

namespace ControlGroups
{
    // 정착민 목록 탭의 구역 버튼으로 한 명의 허가 구역을 바꾸면, 그 폰이 선택돼 있고 2명 이상 선택이면 선택 전원에 같은 구역.
    // Area Exclusion 없이 Control Groups 만 써도 되도록 여기 따로 둔다. 둘 다 켜져 있으면 Area Exclusion 이 DoAreaSelector 를
    // 통째로 대신 그리고(프리픽스 false) 자기도 전원에 적용하지만, Harmony 는 그래도 포스트픽스를 부르므로 여기서 한 번 더 같은
    // 값을 넣게 된다 — 이미 같은 구역이면 건너뛰어 결과는 같다. 제외 구역은 Area Exclusion 기능이라 여기서 다루지 않는다.
    [HarmonyPatch(typeof(AreaAllowedGUI), "DoAreaSelector")]
    public static class Patch_DoAreaSelector_Multi
    {
        public static void Prefix(Pawn p, out Area __state)
        {
            __state = p?.playerSettings?.AreaRestrictionInPawnCurrentMap;
        }

        public static void Postfix(Pawn p, Area __state)
        {
            if (p?.playerSettings == null) return;
            Area now = p.playerSettings.AreaRestrictionInPawnCurrentMap;
            if (now == __state) return;
            Selector sel = Find.Selector;
            if (sel == null || sel.NumSelected < 2 || !sel.IsSelected(p)) return;
            foreach (object o in sel.SelectedObjectsListForReading)
            {
                if (!(o is Pawn t) || t == p || t.playerSettings == null || !t.playerSettings.SupportsAllowedAreas) continue;
                if (now != null && t.MapHeld != now.Map) continue; // 다른 맵 폰은 그 맵 구역이 아님. "제한 없음"은 전원
                if (t.playerSettings.AreaRestrictionInPawnCurrentMap != now)
                    t.playerSettings.AreaRestrictionInPawnCurrentMap = now;
            }
        }
    }
}
