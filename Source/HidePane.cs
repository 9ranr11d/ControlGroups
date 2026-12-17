using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace ControlGroups
{
    // 여러 개를 골랐을 때 바닐라 검사 창은 제목("인간 x34")뿐이라 숨긴다(2026-12-17 사용자 요청).
    // 창 높이를 0, PaneTopY 를 화면 맨 아래(하단 탭 줄 35 위)로 돌려 선택 격자·정책 섹션이 바닥까지 내려오게 한다.
    // RimHUD 도 PaneTopY·PaneSizeFor 를 prefix 로 바꾸므로 우리는 Postfix + Priority.Last 로 그 뒤에 덮는다(여러 개 선택일 때만).
    // 탭이 있는 다중 선택(같은 저장 그룹 선반들)·구역 지정 도구 사용 중은 창이 하는 일이 있어 그대로 둔다
    public static class HidePane
    {
        const float BottomBar = 35f;
        static int frame = -1;
        static bool cached;

        public static bool Active(IInspectPane pane)
        {
            if (Time.frameCount == frame) return cached;
            frame = Time.frameCount;
            cached = Compute(pane);
            return cached;
        }

        static bool Compute(IInspectPane pane)
        {
            if (Current.ProgramState != ProgramState.Playing || WorldRendererUtility.WorldSelected) return false;
            if (!(pane is MainTabWindow_Inspect)) return false;
            if (Find.DesignatorManager?.SelectedDesignator != null) return false;
            Selector sel = Find.Selector;
            if (sel == null || sel.NumSelected <= 1) return false;
            if (pane.CurTabs != null) return false;
            // 선택 격자와 같은 기준 — 맵 위 Thing 이 둘 이상이어야 격자가 대신 보여 준다
            int n = 0;
            List<object> selected = sel.SelectedObjects;
            for (int i = 0; i < selected.Count && n < 2; i++)
                if (selected[i] is Thing t && t.Spawned) n++;
            return n >= 2;
        }

        public static float BottomY => UI.screenHeight - BottomBar;

        // 창 크기는 MainTabWindow_Inspect.DoWindowContents 가 RequestedTabSize 변화를 볼 때만 다시 잡는데,
        // 높이 0 창에선 그게 늦을 수 있으니 숨김 상태가 바뀌는 순간 직접 다시 잡는다(ExtraOnGUI 에서 부름)
        static MethodInfo setSize;
        static bool lastActive;
        public static void SyncWindow(IInspectPane pane)
        {
            if (!(pane is MainTabWindow_Inspect w)) return;
            bool now = Active(pane);
            if (now == lastActive) return;
            lastActive = now;
            if (setSize == null) setSize = AccessTools.Method(typeof(Window), "SetInitialSizeAndPosition");
            setSize?.Invoke(w, null);
        }
    }

    [HarmonyPatch(typeof(InspectPaneUtility), nameof(InspectPaneUtility.PaneSizeFor))]
    public static class Patch_HidePane_Size
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(IInspectPane pane, ref Vector2 __result)
        {
            if (HidePane.Active(pane)) __result.y = 0f;
        }
    }

    [HarmonyPatch(typeof(MainTabWindow_Inspect), nameof(MainTabWindow_Inspect.PaneTopY), MethodType.Getter)]
    public static class Patch_HidePane_TopY
    {
        [HarmonyPriority(Priority.Last)]
        public static void Postfix(MainTabWindow_Inspect __instance, ref float __result)
        {
            if (HidePane.Active(__instance)) __result = HidePane.BottomY;
        }
    }

    // 높이 0 이라 안 보이지만 제목 글씨가 창 밖으로 그려지지 않게 내용도 건너뛴다
    [HarmonyPatch(typeof(InspectPaneUtility), nameof(InspectPaneUtility.InspectPaneOnGUI))]
    public static class Patch_HidePane_Contents
    {
        [HarmonyPriority(Priority.First)]
        public static bool Prefix(IInspectPane pane)
        {
            return !HidePane.Active(pane);
        }
    }
}
