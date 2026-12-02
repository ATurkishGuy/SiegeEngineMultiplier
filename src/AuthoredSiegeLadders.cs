using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace SiegeEngineMultiplier
{
    internal sealed class AuthoredSiegeLadders : MissionLogic
    {
        private readonly List<SiegeLadder> _opened = new List<SiegeLadder>();
        private float _nextReport;

        // Debug only: proves troops really use an opened ladder (state and attackers at the top).
        public override void OnMissionTick(float dt)
        {
            if (_opened.Count == 0 || !SubModule.DebugEnabled || Mission.CurrentTime < _nextReport)
                return;
            _nextReport = Mission.CurrentTime + 10f;
            foreach (var ladder in _opened)
            {
                var top = FindLanding(ladder);
                int atTop = !top.IsValid ? 0 : Mission.Agents.Count(agent => agent.IsActive() && agent.Team == Mission.AttackerTeam &&
                    agent.Position.DistanceSquared(top.GlobalPosition) < 9f);
                SubModule.Log($"  ladder {ladder.OnWallNavMeshId} t={Mission.CurrentTime:0}: state={ladder.State} attackersAtTop={atTop}");
            }
        }

        public override void OnAfterDeploymentFinished()
        {
            if (!Mission.IsSiegeBattle || Mission.IsSallyOutBattle)
                return;

            RestoreAlternateLadders();
        }

        private void RestoreAlternateLadders()
        {
            var towers = Mission.ActiveMissionObjects.OfType<SiegeTower>()
                .Where(tower => !tower.IsDeactivated && !tower.IsDestroyed && tower.TargetCastlePosition != null)
                .Select(tower => Mission.Scene.GetPathWithName(tower.PathEntity))
                .Where(path => path != null && path.GetTotalLength() > 0f)
                .Select(path => path.GetFrameForDistance(path.GetTotalLength()).origin)
                .ToList();
            var all = Mission.MissionObjects.OfType<SiegeLadder>().ToList();
            var active = all.Where(ladder => !ladder.IsDisabled && !ladder.IsDeactivated && !ladder.IsDestroyed).ToList();
            var groups = new HashSet<int>(active.Select(ladder => ladder.OnWallNavMeshId));
            var landings = active.Select(FindLanding).Where(point => point.IsValid)
                .Select(point => point.GlobalPosition).ToList();
            var available = all.Where(ladder => ladder.IsDisabled && !ladder.IsDestroyed &&
                ladder.TargetCastlePosition is WallSegment && ladder.OnWallNavMeshId > 0).ToList();
            SubModule.Log($"ladders: active={active.Count}, spare={available.Count}, towers={towers.Count}");
            if (available.Count == 0)
                return;
            int restored = 0;

            var scene = Mission.Scene;
            var navGroups = new HashSet<int>();
            for (int index = 0, count = scene.GetNavMeshFaceCount(); index < count; index++)
                navGroups.Add(scene.GetIdOfNavMeshFace(index));

            foreach (var ladder in available)
            {
                string skip = !ladder.GameEntity.IsValid ? "invalid entity"
                    : groups.Contains(ladder.OnWallNavMeshId) ? "shares wall link with an open ladder"
                    : !navGroups.Contains(ladder.OnWallNavMeshId) ? "wall link missing in scene"
                    : !FindLanding(ladder).IsValid ? "no landing point" : null;
                var top = skip == null ? FindLanding(ladder).GlobalPosition : Vec3.Zero;
                if (skip == null && towers.Any(item => Math.Abs(item.z - ladder.GameEntity.GlobalPosition.z) < 4f &&
                        item.AsVec2.DistanceSquared(top.AsVec2) < 36f))
                    skip = "next to a siege tower ramp";
                else if (skip == null && landings.Any(existing => Math.Abs(existing.z - top.z) < 2f &&
                        existing.AsVec2.DistanceSquared(top.AsVec2) < 9f))
                    skip = "next to an open ladder";
                if (skip != null)
                {
                    SubModule.Log($"  ladder {ladder.OnWallNavMeshId}: not opened ({skip})");
                    continue;
                }
                groups.Add(ladder.OnWallNavMeshId);
                landings.Add(top);

                ladder.SetEnabled(isParentObject: true);
                ladder.GameEntity.SetVisibilityExcludeParents(true);
                ladder.GameEntity.SetPhysicsState(isEnabled: true, setChildren: false);
                ladder.SetScriptComponentToTick(ladder.GetTickRequirement());
                ladder.Activate();
                ladder.SetAbilityOfFaces(ladder.State == SiegeLadder.LadderState.OnWall);
                foreach (var team in Mission.Teams)
                    if (team.TeamAI is TeamAISiegeComponent ai && !ai.PrimarySiegeWeapons.Contains(ladder))
                        ai.PrimarySiegeWeapons.Add(ladder);
                var lane = TeamAISiegeComponent.SiegeLanes?.FirstOrDefault(candidate => candidate.LaneSide == ladder.WeaponSide);
                if (lane != null && !lane.PrimarySiegeWeapons.Contains(ladder))
                {
                    lane.PrimarySiegeWeapons.Add(ladder);
                    lane.RefreshLane();
                }
                restored++;
                _opened.Add(ladder);
                SubModule.Debug($"  restored authored ladder {ladder.OnWallNavMeshId}; towers={towers.Count}");
            }
            SubModule.Log($"ladders: opened {restored} spare ladders");
            if (restored > 0)
                RefreshFormationBehaviors();
        }

        // Formation behaviours copy the usable siege weapons when they are created, before the spare
        // ladders were opened, so the AI would never carry them. Hand the new ladders to them.
        private static readonly FieldInfo UseMachinesList = typeof(BehaviorUseSiegeMachines).GetField("_primarySiegeWeapons", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BehaviorSide = typeof(BehaviorComponent).GetField("_behaviorSide", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo ResetAssault = typeof(BehaviorAssaultWalls).GetMethod("ResetOrderPositions", BindingFlags.Instance | BindingFlags.NonPublic);

        private void RefreshFormationBehaviors()
        {
            if (Mission.AttackerTeam == null || UseMachinesList == null || BehaviorSide == null || ResetAssault == null)
            {
                SubModule.Log("ladders: could not hand ladders to the AI (game version changed?)");
                return;
            }
            int handed = 0;
            foreach (var formation in Mission.AttackerTeam.FormationsIncludingEmpty)
            {
                var use = formation.AI.GetBehavior<BehaviorUseSiegeMachines>();
                if (use != null && UseMachinesList.GetValue(use) is List<SiegeWeapon> list)
                {
                    var side = (FormationAI.BehaviorSide)BehaviorSide.GetValue(use);
                    foreach (var ladder in _opened.Where(l => l.WeaponSide == side && !list.Contains(l)))
                    {
                        list.Add(ladder);
                        handed++;
                    }
                }
                var assault = formation.AI.GetBehavior<BehaviorAssaultWalls>();
                if (assault != null)
                    ResetAssault.Invoke(assault, null);
            }
            SubModule.Log($"ladders: handed to AI formations ({handed} links)");
        }

        private static WeakGameEntity FindLanding(SiegeLadder ladder) =>
            ladder.StandingPoints.FirstOrDefault(point => point.GameEntity.HasTag(ladder.DefenderTag))
                ?.GameEntity ?? WeakGameEntity.Invalid;
    }
}
