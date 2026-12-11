using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Utility;
using UnityEngine;
using Verse;

namespace ControlGroups
{
    // 스타2 스마트 캐스트처럼 "나눠 찍기": 같은 명령을 가진 것을 여럿 선택하고 대상 지정을 시작하면
    // 클릭 한 번에 한 개만 명령을 받고, 남은 것이 있으면 대상 지정이 이어진다(3개면 3번 클릭).
    //  - 포탑(박격포 등) 강제 공격: 바닐라는 선택된 포탑 전부가 같은 대상을 노림
    //  - 정착민의 소모성·충전식 장비(정신충격창 등 IReloadableComp, 일회용 로켓 Verb_ShootOneUse): 바닐라는 전원이 같은 대상
    //  - 능력(응고·관통 가시 등): 선택된 정착민 중 같은 능력을 지금 쓸 수 있는 사람들
    // 클릭마다 남은 것 중 그 대상에 쓸 수 있고 가장 가까운 것이 맡는다. 우클릭/Esc 로 중간에 끝낸다.
    // Alt(Option)+클릭: 바닐라 그대로(포탑·장비는 전부 한 대상) 후 끝. 일반 총기 공격은 건드리지 않는다.
    public static class SplitTargeting
    {
        private class Entry
        {
            public Thing caster;
            public ITargetingSource source;
            public Ability ability;          // 능력이면
            public Building_Turret turret;   // 포탑이면
        }

        private static List<Entry> remaining;
        private static int total;
        internal static bool restarting;
        internal static bool pendingRestart;
        private static bool ordering;            // 이번 클릭을 우리가 처리함(바닐라 Shift 재시작이 세션을 다시 만들지 않게)
        private static bool requiresAvailableVerb = true;

        private static readonly PropertyInfo canSetForcedTarget =
            AccessTools.Property(typeof(Building_TurretGun), "CanSetForcedTarget");
        private static readonly PropertyInfo mortarOverhead =
            AccessTools.Property(typeof(Building_TurretGun), "IsMortarOrProjectileFliesOverhead");
        private static readonly MethodInfo currentTargetUnderMouse =
            AccessTools.Method(typeof(Targeter), "CurrentTargetUnderMouse");

        // 바닐라가 넘기는 대상은 '지금 소스가 맞힐 수 있는가'로 이미 걸러져 있어, 다른 소스가 맞힐 수 있는 곳도 Invalid 가 된다
        private static LocalTargetInfo RawTarget(Targeter targeter) =>
            (LocalTargetInfo)currentTargetUnderMouse.Invoke(targeter, new object[] { false });

        private static readonly Func<LocalTargetInfo, ITargetingSource> getter = GetterFor;

        public static bool Active
        {
            get
            {
                if (remaining == null) return false;
                ITargetingSource cur = Find.Targeter.targetingSource;
                if (cur == null) return false;
                for (int i = 0; i < remaining.Count; i++)
                    if (remaining[i].source == cur) return true;
                return false;
            }
        }

        public static void Clear()
        {
            remaining = null;
            total = 0;
            pendingRestart = false;
        }

        public static void OnStopTargeting()
        {
            if (!pendingRestart && !ordering) Clear();
        }

        // 대상 지정이 (우리 재시작이 아닌 이유로) 시작될 때 선택에서 같은 명령을 가진 것을 모은다
        public static void OnBeginTargeting(Targeter targeter, ITargetingSource source, bool requiresAvailable)
        {
            if (restarting || ordering) return;
            Clear();
            requiresAvailableVerb = requiresAvailable;
            if (source == null || Find.Selector.NumSelected < 2) return;
            List<Entry> list = Build(source);
            if (list == null || list.Count < 2) return;
            remaining = list;
            total = list.Count;
            targeter.targetingSourceGetter = getter;
        }

        private static List<Entry> Build(ITargetingSource source)
        {
            Map map = Find.CurrentMap;
            List<object> sel = Find.Selector.SelectedObjects;
            var list = new List<Entry>();

            if (source is Verb_CastAbility vca)
            {
                if (vca.ability == null || vca.DestinationSelector != null) return null;
                AbilityDef def = vca.ability.def;
                if (def.targetWorldCell) return null;
                foreach (object o in sel)
                {
                    if (!(o is Pawn p) || p.Map != map || p.abilities == null || !Controllable(p)) continue;
                    Ability ab = p.abilities.GetAbility(def, includeTemporary: true);
                    if (ab == null || !ab.CanQueueCast || ab.verb == null || ab.GizmoDisabled(out _)) continue;
                    list.Add(new Entry { caster = p, source = ab.verb, ability = ab });
                }
                return list;
            }

            Verb verb = source.GetVerb;
            if (verb == null) return null;

            if (source.CasterIsPawn)
            {
                if (!(verb is Verb_ShootOneUse || verb.DirectOwner is IReloadableComp)) return null;
                foreach (object o in sel)
                {
                    if (!(o is Pawn p) || p.Map != map || !Controllable(p)) continue;
                    Verb v = SameVerb(p, verb.verbProps);
                    if (v == null || !v.Available()) continue;
                    list.Add(new Entry { caster = p, source = v });
                }
                return list;
            }

            if (source.Caster is Building_Turret)
            {
                foreach (object o in sel)
                {
                    if (!(o is Building_Turret t) || t.Map != map || t.AttackVerb == null) continue;
                    if (t.Faction != Faction.OfPlayer) continue;
                    if (t is Building_TurretGun)
                    {
                        if (canSetForcedTarget != null && !(bool)canSetForcedTarget.GetValue(t)) continue;
                        if (mortarOverhead != null && (bool)mortarOverhead.GetValue(t) && t.Position.Roofed(map)) continue;
                    }
                    list.Add(new Entry { caster = t, source = t.AttackVerb, turret = t });
                }
                return list;
            }
            return null;
        }

        private static bool Controllable(Pawn p) =>
            p.Faction == Faction.OfPlayer && !p.Downed && !p.InMentalState && !p.Dead;

        private static Verb SameVerb(Pawn p, VerbProperties props)
        {
            if (p.equipment != null)
                foreach (Verb v in p.equipment.AllEquipmentVerbs)
                    if (v.verbProps == props) return v;
            if (p.apparel != null)
                foreach (Verb v in p.apparel.AllApparelVerbs)
                    if (v.verbProps == props) return v;
            return null;
        }

        private static void Prune()
        {
            if (remaining == null) return;
            Map map = Find.CurrentMap;
            remaining.RemoveAll(e =>
                e.caster == null || e.caster.Destroyed || e.caster.Map != map ||
                !Find.Selector.IsSelected(e.caster) ||
                (e.caster is Pawn p && !Controllable(p)) ||
                (e.ability != null && (!e.ability.CanQueueCast || e.ability.GizmoDisabled(out _))) ||
                (e.ability == null && e.turret == null && !e.source.GetVerb.Available()));
        }

        private static bool CanUseOn(Entry e, LocalTargetInfo t)
        {
            if (!t.IsValid || !Find.Selector.IsSelected(e.caster)) return false;
            if (e.turret != null) return e.turret.AttackVerb.CanHitTarget(t);
            if (!e.source.ValidateTarget(t, showMessages: false)) return false;
            // Shift(예약) 중이면 이동이 끝난 뒤 쏘므로 '지금 자리에서 맞힐 수 있나'는 보지 않는다
            // (QueuedForceTarget 과 같은 기준. 도착 후 못 맞히면 바닐라 AttackStatic 대로 대기)
            if (e.ability == null && e.source.GetVerb != null && !KeyBindingDefOf.QueueOrder.IsDown
                && !e.source.GetVerb.CanHitTarget(t)) return false;
            return true;
        }

        // 커서 아래 대상에 쓸 수 있는 것 중 가장 가까운 것. 없으면 null(지금 것 유지)
        private static ITargetingSource GetterFor(LocalTargetInfo _)
        {
            if (!Active) return null;   // 다른 대상 지정으로 바뀐 뒤 남은 getter 가 소스를 되살리지 않게
            return BestFor(RawTarget(Find.Targeter))?.source;
        }

        private static Entry BestFor(LocalTargetInfo t)
        {
            if (remaining == null || !t.IsValid) return null;
            Entry best = null;
            float bestD = float.MaxValue;
            foreach (Entry e in remaining)
            {
                if (!CanUseOn(e, t)) continue;
                float d = e.caster.Position.DistanceToSquared(t.Cell);
                if (d < bestD) { bestD = d; best = e; }
            }
            return best;
        }

        // 클릭: 하나만 명령. false 면 바닐라 실행 안 함
        public static bool OnOrder(Targeter targeter)
        {
            if (!Active) return true;
            ordering = true;
            LocalTargetInfo target = RawTarget(targeter);

            // Alt+클릭: 남은 것 전부 같은 대상, 그리고 끝
            if (Event.current != null && Event.current.alt)
            {
                foreach (Entry e in remaining) Order(e, target);
                Clear();
                return false;
            }

            Entry cur = BestFor(target) ?? remaining.Find(e => e.source == targeter.targetingSource);
            if (cur == null || !target.IsValid)
            {
                pendingRestart = true;   // 그대로 계속 지정
                return false;
            }
            if (Order(cur, target)) remaining.Remove(cur);
            Prune();
            if (remaining.Count > 0) pendingRestart = true;
            else Clear();
            return false;
        }

        private static bool Order(Entry e, LocalTargetInfo target)
        {
            if (!target.IsValid) return false;
            if (e.turret != null)
            {
                e.turret.OrderAttack(target);              // 사거리 밖이면 바닐라가 메시지를 띄우고 무시
                return e.turret.ForcedTarget == target;
            }
            if (!CanUseOn(e, target)) return false;
            e.source.OrderForceTarget(target);
            return true;
        }

        public static void AfterInput(Targeter targeter)
        {
            if (!ordering) return;
            ordering = false;
            if (!pendingRestart)
            {
                // 우리가 마지막 것을 처리했는데 바닐라(Shift 다중 지정)가 다시 열었으면 닫는다
                if (remaining == null && targeter.IsTargeting) targeter.StopTargeting();
                return;
            }
            pendingRestart = false;
            Prune();
            if (remaining == null || remaining.Count == 0)
            {
                Clear();
                if (targeter.IsTargeting) targeter.StopTargeting();
                return;
            }
            restarting = true;
            try
            {
                ITargetingSource next = BestFor(RawTarget(targeter))?.source ?? remaining[0].source;
                targeter.BeginTargeting(next, null, allowNonSelectedTargetingSource: false, getter, null, requiresAvailableVerb);
            }
            finally { restarting = false; }
        }

        public static void OnGUI()
        {
            if (!Active) return;
            Vector2 m = Event.current.mousePosition;
            Text.Font = GameFont.Small;
            string label = "CG_SplitRemaining".Translate(remaining.Count, total);
            Vector2 size = Text.CalcSize(label);
            Rect r = new Rect(m.x - size.x / 2f, m.y + 40f, size.x + 8f, size.y);
            bool wrap = Text.WordWrap;
            Text.WordWrap = false;
            GUI.color = new Color(1f, 1f, 1f, 0.9f);
            Widgets.Label(r, label);
            GUI.color = Color.white;
            Text.WordWrap = wrap;
        }

        public static void OnUpdate()
        {
            if (!Active) return;
            // 남은 것들 표시(지금 맡을 것은 바닐라 범위 원으로 이미 보임)
            foreach (Entry e in remaining)
                if (e.caster.Spawned) GenDraw.DrawTargetHighlight(e.caster);
        }
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.BeginTargeting),
        new[] { typeof(ITargetingSource), typeof(ITargetingSource), typeof(bool), typeof(Func<LocalTargetInfo, ITargetingSource>), typeof(Action), typeof(bool) })]
    public static class Patch_Targeter_BeginTargeting_Split
    {
        public static void Postfix(Targeter __instance, ITargetingSource source, bool requiresAvailableVerb)
        {
            if (__instance.targetingSource == source) SplitTargeting.OnBeginTargeting(__instance, source, requiresAvailableVerb);
        }
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.StopTargeting))]
    public static class Patch_Targeter_StopTargeting_Split
    {
        public static void Postfix() => SplitTargeting.OnStopTargeting();
    }

    [HarmonyPatch(typeof(Targeter), "OrderVerbForceTarget")]
    public static class Patch_Targeter_OrderVerbForceTarget_Split
    {
        public static bool Prefix(Targeter __instance) => SplitTargeting.OnOrder(__instance);
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.ProcessInputEvents))]
    public static class Patch_Targeter_ProcessInputEvents_Split
    {
        public static void Postfix(Targeter __instance) => SplitTargeting.AfterInput(__instance);
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.TargeterOnGUI))]
    public static class Patch_Targeter_TargeterOnGUI_Split
    {
        public static void Postfix() => SplitTargeting.OnGUI();
    }

    [HarmonyPatch(typeof(Targeter), nameof(Targeter.TargeterUpdate))]
    public static class Patch_Targeter_TargeterUpdate_Split
    {
        public static void Postfix() => SplitTargeting.OnUpdate();
    }
}
