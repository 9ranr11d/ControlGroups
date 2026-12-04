using HarmonyLib;
using RimWorld;
using Verse;

namespace ControlGroups
{
    // 이동을 걸어 둔 뒤 Shift+공격 명령으로 사격을 예약하려 하면, 바닐라 Targeter 는 "지금 자리에서 맞힐 수 있는가"로
    // 대상을 거른다(CurrentTargetUnderMouse 의 mustBeHittableNowIfNotMelee — 폰이 아닌 대상에만 적용, 커서도 '사격 불가').
    // 예약 명령은 이동이 끝난 뒤에 실행되므로 지금 자리 기준 검사는 맞지 않는다.
    // → Shift(예약 키)를 누르고 있고 쏘는 쪽이 폰일 때만 그 검사를 끈다. 예약된 AttackStatic 은 도착한 자리에서
    //   바닐라대로 맞힐 수 있으면 쏘고, 못 맞히면 그 자리에서 기다린다. 포탑·Shift 없는 명령은 바닐라 그대로.
    [HarmonyPatch(typeof(Targeter), "CurrentTargetUnderMouse")]
    public static class Patch_Targeter_CurrentTargetUnderMouse
    {
        public static void Prefix(Targeter __instance, ref bool mustBeHittableNowIfNotMelee)
        {
            if (!mustBeHittableNowIfNotMelee) return;
            ITargetingSource src = __instance.targetingSource;
            if (src == null || !src.CasterIsPawn) return;
            if (!KeyBindingDefOf.QueueOrder.IsDown) return;
            mustBeHittableNowIfNotMelee = false;
        }
    }

    // 우클릭 메뉴의 "사격"(FloatMenuUtility.GetRangedAttackAction)도 같은 문제: 지금 자리에서 CanHitTarget 이 거짓이면
    // "범위를 벗어남"·"맞힐 수 없음" 으로 막는다(폰 대상 포함). Shift(예약)로 우클릭할 때만 그 검사를 통과시킨다.
    // 만들어진 동작은 TryTakeOrderedJob 이 Shift 를 보고 큐에 넣으므로, 이동이 끝난 뒤 바닐라 AttackStatic 으로 실행된다.
    // 소집·폭력 불가·이념 등 나머지 검사는 그대로. Shift 없는 우클릭은 바닐라.
    [HarmonyPatch(typeof(FloatMenuUtility), nameof(FloatMenuUtility.GetRangedAttackAction))]
    public static class Patch_FloatMenuUtility_GetRangedAttackAction
    {
        // 메뉴는 메인 스레드에서 만들지만, 혹시 모를 다른 스레드 호출과 섞이지 않게 스레드별로 둔다
        [System.ThreadStatic] internal static Pawn bypassFor;

        public static void Prefix(Pawn pawn)
        {
            bypassFor = KeyBindingDefOf.QueueOrder.IsDown ? pawn : null;
        }

        public static void Finalizer()
        {
            bypassFor = null;
        }
    }

    [HarmonyPatch(typeof(Verb), nameof(Verb.CanHitTarget))]
    public static class Patch_Verb_CanHitTarget_QueuedMenu
    {
        public static void Postfix(Verb __instance, ref bool __result)
        {
            Pawn p = Patch_FloatMenuUtility_GetRangedAttackAction.bypassFor;
            if (!__result && p != null && __instance.CasterPawn == p)
            {
                __result = true;
            }
        }
    }
}
