using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace SiegeEngineMultiplier
{
    // Scales the damage of siege engine projectiles (ballista bolts, boulders, fire pots) after each hit:
    // walls, gates and engines lose the extra hit points (or get the reduction back); troops likewise.
    // A hit that already destroyed something or killed a soldier cannot be undone by a reduction.
    internal sealed class SiegeDamage : MissionLogic
    {
        private readonly HashSet<string> _ammo = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<DestructableComponent> _hooked = new HashSet<DestructableComponent>();
        private readonly List<(DestructableComponent Target, Agent Attacker, MissionWeapon Weapon, ScriptComponentBehavior Script, int Extra)> _pending =
            new List<(DestructableComponent, Agent, MissionWeapon, ScriptComponentBehavior, int)>();
        private float _nextScan;
        private bool _applying;
        private readonly List<(Agent Agent, Agent Attacker, float Extra)> _pendingTroops = new List<(Agent, Agent, float)>();
        private int _structureHits, _troopHits;
        private float _nextReport = 30f;

        private static float StructureFactor => SemSettings.Current.DamageToStructuresPercent / 100f;
        private static float TroopFactor => SemSettings.Current.DamageToTroopsPercent / 100f;

        public override void OnMissionTick(float dt)
        {
            if (_pending.Count > 0)
                ApplyPending();
            if (_pendingTroops.Count > 0)
                ApplyPendingTroops();
            if (SubModule.DebugEnabled && Mission.CurrentTime >= _nextReport && (_structureHits > 0 || _troopHits > 0))
            {
                _nextReport = Mission.CurrentTime + 30f;
                SubModule.Log($"siege damage t={Mission.CurrentTime:0}: adjusted {_structureHits} structure hits, {_troopHits} soldier hits");
            }
            if (Mission.CurrentTime < _nextScan)
                return;
            _nextScan = Mission.CurrentTime + 2f;
            try
            {
                foreach (var weapon in Mission.MissionObjects.OfType<RangedSiegeWeapon>())
                    if (!string.IsNullOrEmpty(weapon.MissileItemID))
                        _ammo.Add(weapon.MissileItemID);
                if (Math.Abs(StructureFactor - 1f) < 0.001f)
                    return;
                int before = _hooked.Count;
                foreach (var target in Mission.MissionObjects.OfType<DestructableComponent>())
                    if (_hooked.Add(target))
                        target.OnHitTaken += OnStructureHit;
                if (_hooked.Count != before)
                    SubModule.Debug($"siege damage: watching {_hooked.Count} destructible parts, ammo [{string.Join(", ", _ammo)}]");
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR siege damage scan (disabled): " + e.Message);
                _nextScan = float.MaxValue;
            }
        }

        private void ApplyPending()
        {
            var hits = _pending.ToArray();
            _pending.Clear();
            _applying = true;
            try
            {
                foreach (var hit in hits)
                {
                    if (hit.Target.IsDestroyed || hit.Target.IsDisabled || !hit.Target.GameEntity.IsValid)
                        continue;
                    var frame = hit.Target.GameEntity.GetGlobalFrame();
                    hit.Target.TriggerOnHit(hit.Attacker != null && hit.Attacker.IsActive() ? hit.Attacker : null,
                        hit.Extra, frame.origin, frame.rotation.f, hit.Weapon, -1, hit.Script);
                }
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR extra siege damage (disabled): " + e.Message);
                _nextScan = float.MaxValue;
                foreach (var target in _hooked)
                    target.OnHitTaken -= OnStructureHit;
                _hooked.Clear();
            }
            finally { _applying = false; }
        }

        private void ApplyPendingTroops()
        {
            var hits = _pendingTroops.ToArray();
            _pendingTroops.Clear();
            foreach (var hit in hits)
            {
                if (!hit.Agent.IsActive())
                    continue;
                if (hit.Agent.Health > hit.Extra)
                {
                    hit.Agent.Health -= hit.Extra;
                    continue;
                }
                // A fresh blow like the game's own scripted kills; reusing the projectile's blow crashes the engine.
                var killing = new Blow(hit.Attacker != null && hit.Attacker.IsActive() ? hit.Attacker.Index : -1);
                killing.WeaponRecord.FillAsMeleeBlow(null, null, -1, 0);
                killing.DamageType = DamageTypes.Blunt;
                killing.BaseMagnitude = hit.Extra;
                killing.InflictedDamage = (int)Math.Ceiling(hit.Extra);
                killing.GlobalPosition = hit.Agent.Position;
                killing.DamagedPercentage = 1f;
                killing.DamageCalculated = true;
                hit.Agent.Die(killing);
            }
        }

        private bool IsSiegeAmmo(in MissionWeapon weapon)
        {
            if (weapon.IsEmpty)
                return false;
            var item = weapon.Item;
            if (item != null && _ammo.Contains(item.StringId))
                return true;
            var cls = weapon.CurrentUsageItem?.WeaponClass;
            return cls == WeaponClass.Boulder || cls == WeaponClass.BallistaBoulder || cls == WeaponClass.BallistaStone;
        }

        private void OnStructureHit(DestructableComponent target, Agent attacker, in MissionWeapon weapon,
            ScriptComponentBehavior attackerScript, int damage)
        {
            if (_applying || damage <= 0 || target.IsDestroyed || !IsSiegeAmmo(weapon))
                return;
            float factor = StructureFactor;
            _structureHits++;
            if (factor > 1f)
            {
                int extra = (int)Math.Round(damage * (factor - 1f));
                // Applied on the next tick: hitting again inside the engine's own hit handling can crash it.
                if (extra > 0)
                    _pending.Add((target, attacker, weapon, attackerScript, extra));
            }
            else
            {
                target.HitPoint = Math.Min(target.MaxHitPoint, target.HitPoint + damage * (1f - factor));
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon,
            in Blow blow, in AttackCollisionData attackCollisionData)
        {
            float factor = TroopFactor;
            if (Math.Abs(factor - 1f) < 0.001f || affectedAgent == null || blow.InflictedDamage <= 0 ||
                !IsSiegeAmmo(affectorWeapon))
                return;
            _troopHits++;
            if (factor < 1f)
            {
                if (affectedAgent.IsActive())
                    affectedAgent.Health = Math.Min(affectedAgent.HealthLimit,
                        affectedAgent.Health + blow.InflictedDamage * (1f - factor));
                return;
            }
            if (affectedAgent.IsActive())
                _pendingTroops.Add((affectedAgent, affectorAgent, blow.InflictedDamage * (factor - 1f)));
        }
    }
}
