using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Path = System.IO.Path;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace SiegeEngineMultiplier
{
    public class SubModule : MBSubModuleBase
    {
        private static readonly string LogPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(typeof(SubModule).Assembly.Location), "..", "..", "SiegeEngineMultiplier.log"));

        internal static void Log(string message)
        {
            try
            {
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Per-candidate placement detail and AI tracking: SEM_DEBUG=1.
        private static readonly bool DebugFromEnvironment = Environment.GetEnvironmentVariable("SEM_DEBUG") == "1";
        internal static bool DebugEnabled => DebugFromEnvironment;

        internal static void Debug(string message)
        {
            if (DebugEnabled)
                Log(message);
        }

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            // keep the log small for players: start fresh once it passes 1 MB
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1024 * 1024)
                    File.Delete(LogPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            SemSettings.LoadEditable();
            try
            {
                TaleWorlds.MountAndBlade.Module.CurrentModule.AddInitialStateOption(new InitialStateOption(
                    "SiegeEngineMultiplierSettings", new TaleWorlds.Localization.TextObject("Siege Settings"), 9990,
                    SettingsScreen.Open, () => (false, null)));
            }
            catch (Exception e) { Log("ERROR adding main menu button: " + e.Message); }
        }

        // Ctrl+F9 opens the settings window on the campaign map. Read through Win32 like a hotkey,
        // because the engine's key state can miss a short tap between frames.
        private static bool _hotkeyDown;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        // Game window has focus (GameFocused() does not exist before v1.5).
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        private static bool GameFocused()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            try
            {
                bool down = (GetAsyncKeyState(0x78) & 0x8000) != 0 && (GetAsyncKeyState(0x11) & 0x8000) != 0; // F9 + Ctrl
                bool pressed = down && !_hotkeyDown;
                _hotkeyDown = down;
                if (pressed && GameFocused() && Mission.Current == null &&
                    GameStateManager.Current?.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)
                    SettingsScreen.Open();
            }
            catch (Exception e) { Log("ERROR opening settings: " + e.Message); }
        }

        private static bool _menuRegistered;

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            if (_menuRegistered)
                return;
            _menuRegistered = true;
            try { SemSettings.RegisterMcm(); }
            catch (Exception e) { Log("ERROR settings menu: " + e); }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            if (!GameNetwork.IsSessionActive && mission.GetMissionBehavior<MissionSiegeEnginesLogic>() != null)
            {
                SemSettings.Reload();
                mission.AddMissionBehavior(new SiegeEngineCloner());
                mission.AddMissionBehavior(new AuthoredSiegeLadders());
                mission.AddMissionBehavior(new SiegeEngineMarkers());
                if (SemSettings.Current.ChangesDamage)
                    mission.AddMissionBehavior(new SiegeDamage());
            }
        }
    }

    internal sealed class SiegeEngineCloner : MissionLogic
    {
        private const float BatteryGap = 3f;
        private const float DefenderInfillGap = 1.75f;
        private static readonly BattleSideEnum[] Sides = { BattleSideEnum.Attacker, BattleSideEnum.Defender };
        private static readonly int[] Directions = { 1, -1 };
        private static readonly Vec3 Up = new Vec3(0f, 0f, 1f);

        private readonly Dictionary<WeakGameEntity, RangedSiegeWeapon> _clones = new Dictionary<WeakGameEntity, RangedSiegeWeapon>();
        private readonly HashSet<RangedSiegeWeapon> _aiCrews = new HashSet<RangedSiegeWeapon>();
        private readonly HashSet<RangedSiegeWeapon> _aiFired = new HashSet<RangedSiegeWeapon>();
        private bool _placed;
        private float _startTime;
        private float _nextReport = 15f;

        public override void OnAfterDeploymentFinished() => PlaceEngines();

        public override void OnMissionTick(float dt)
        {
            if (!_placed && Mission.IsDeploymentFinished)
                PlaceEngines();
            if (_placed)
            {
                try { ScaleHealth(); ScaleAmmo(); }
                catch (Exception e) { SubModule.Log("ERROR scaling health: " + e.Message); _nextHealthScan = float.MaxValue; }
            }
            if (_clones.Count == 0 || !SubModule.DebugEnabled)
                return;
            try
            {
                TrackClones();
            }
            catch (Exception e)
            {
                // diagnostics only: never let them crash a battle, stop after the first failure
                SubModule.Log("ERROR tracking (disabled for this battle): " + e);
                _clones.Clear();
            }
        }

        private void TrackClones()
        {

            float elapsed = Mission.CurrentTime - _startTime;
            foreach (var clone in _clones.Values)
            {
                var pilot = clone.PilotAgent;
                if (pilot != null && pilot.IsAIControlled && _aiCrews.Add(clone))
                    SubModule.Debug($"AI crew t={elapsed:F1}s {clone.Side} #{clone.Id.Id} {clone.GetType().Name} agent={pilot.Index}");
            }

            foreach (var missile in Mission.MissilesList)
            {
                if (missile.ShooterAgent?.IsAIControlled == true &&
                    missile.MissionObjectToIgnore is MissionObject source &&
                    _clones.TryGetValue(source.GameEntity.Root, out var clone) &&
                    _aiFired.Add(clone))
                {
                    SubModule.Debug($"AI fired t={elapsed:F1}s {clone.Side} #{clone.Id.Id} {clone.GetType().Name} agent={missile.ShooterAgent.Index} missile={missile.Index}");
                }
            }

            if (elapsed >= _nextReport)
            {
                _nextReport += 15f;
                foreach (var side in Sides)
                {
                    var clones = _clones.Values.Where(w => w.Side == side).ToList();
                    SubModule.Debug($"{Mission.SceneName} t={elapsed:F1}s {side}: active={CountActive(side)}, clones={clones.Count}, ai-crewed={clones.Count(_aiCrews.Contains)}, ai-fired={clones.Count(_aiFired.Contains)}");
                }
            }
        }

        private int CountActive(BattleSideEnum side) =>
            Mission.ActiveMissionObjects.OfType<RangedSiegeWeapon>().Count(w => w.Side == side && IsActive(w));

        private static bool IsActive(SiegeWeapon weapon) => !weapon.IsDestroyed && !weapon.IsDeactivated;

        // Every engine built on the campaign map becomes this many in battle (from the settings).
        private static int Multiplier(RangedSiegeWeapon w) => SemSettings.Current.Multiplier(w);

        // Scales hit points once per destructible part (engines, gates, wall sections); new clones are picked up too.
        private readonly HashSet<DestructableComponent> _scaledHealth = new HashSet<DestructableComponent>();
        private float _nextHealthScan;

        private void ScaleHealth()
        {
            if (Mission.CurrentTime < _nextHealthScan)
                return;
            _nextHealthScan = Mission.CurrentTime + 1f;
            var settings = SemSettings.Current;
            var engines = new Dictionary<DestructableComponent, SiegeWeapon>();
            foreach (var weapon in Mission.MissionObjects.OfType<SiegeWeapon>())
                if (weapon.DestructionComponent != null)
                    engines[weapon.DestructionComponent] = weapon;
            var gates = new HashSet<DestructableComponent>(Mission.MissionObjects.OfType<CastleGate>()
                .Select(gate => gate.GameEntity.GetFirstScriptOfType<DestructableComponent>()).Where(c => c != null));
            foreach (var health in Mission.MissionObjects.OfType<DestructableComponent>())
            {
                if (health.IsDestroyed || _scaledHealth.Contains(health))
                    continue;
                bool engine = engines.TryGetValue(health, out var weapon);
                if (engine && !IsActive(weapon))
                    continue; // inactive deployment variant: scale it once it is placed in the battle
                _scaledHealth.Add(health);
                float factor = engine ? settings.HealthFactor(weapon) : gates.Contains(health) ? settings.GateHealthFactor : settings.WallHealthFactor;
                if (Math.Abs(factor - 1f) < 0.001f)
                    continue;
                float ratio = health.MaxHitPoint > 0f ? health.HitPoint / health.MaxHitPoint : 1f;
                health.MaxHitPoint *= factor;
                health.HitPoint = health.MaxHitPoint * ratio;
                SubModule.Debug($"health x{factor:0.##} {(engine ? weapon.Side + " " + weapon.GetType().Name : gates.Contains(health) ? "gate" : "wall/other")} -> {health.MaxHitPoint:0}");
            }
        }

        // Ammo: each engine (copies too) keeps its own count; scaled once, after the copies are made from the originals.
        private readonly HashSet<RangedSiegeWeapon> _scaledAmmo = new HashSet<RangedSiegeWeapon>();
        private float _nextAmmoScan;

        private void ScaleAmmo()
        {
            if (Mission.CurrentTime < _nextAmmoScan)
                return;
            _nextAmmoScan = Mission.CurrentTime + 1f;
            foreach (var weapon in Mission.MissionObjects.OfType<RangedSiegeWeapon>())
            {
                if (weapon.StartingAmmoCount <= 0 || !IsActive(weapon) || !_scaledAmmo.Add(weapon))
                    continue; // 0 = no limit (ballistas)
                float factor = SemSettings.Current.AmmoFactor(weapon);
                if (Math.Abs(factor - 1f) < 0.001f)
                    continue;
                int start = weapon.StartingAmmoCount, scaled = Math.Max(1, (int)Math.Round(start * factor));
                weapon.StartingAmmoCount = scaled;
                weapon.SetAmmo(Math.Max(0, weapon.AmmoCount + scaled - start));
                SubModule.Debug($"ammo x{factor:0.##} {weapon.Side} {weapon.GetType().Name} #{weapon.Id.Id}: {start} -> {scaled}");
            }
        }

        private void PlaceEngines()
        {
            if (_placed)
                return;

            _placed = true;
            _startTime = Mission.CurrentTime;
            try
            {
                // Disabled deployment alternatives are removed from ActiveMissionObjects.
                var all = Mission.MissionObjects.OfType<RangedSiegeWeapon>().ToList();
                var occupied = Mission.ActiveMissionObjects.OfType<SiegeWeapon>()
                    .Where(IsActive)
                    .Select(w => new Footprint(w.GameEntity.GlobalPosition, Clearance(w), w is RangedSiegeWeapon))
                    .ToList();
                ReserveAssaultRoutes(occupied);

                SubModule.Log($"=== siege {Mission.SceneName} / pid {System.Diagnostics.Process.GetCurrentProcess().Id} ===");
                foreach (var ballista in all.OfType<Ballista>().Where(IsActive))
                    RelocateObstructedBallista(ballista, occupied);
                foreach (var side in Sides)
                {
                    var originals = all.Where(w => w.Side == side && IsActive(w)).ToList();
                    var spots = all.Where(w => w.Side == side && w.IsDisabled && w.GameEntity.IsValid).ToList();
                    var rejected = new Dictionary<string, int>();
                    int wanted = 0;
                    var unfilled = new List<(RangedSiegeWeapon Weapon, int Count)>();
                    SubModule.Log($"{side}: {originals.Count} deployed, {spots.Count} inactive scene variants");

                    foreach (var original in originals)
                    {
                        int want = Multiplier(original) - 1, placed = 0;
                        wanted += want + 1;

                        // 1) designer-made slots of the same engine type
                        foreach (var spot in spots.Where(x => x.GetType() == original.GetType())
                            .OrderByDescending(x => BatteryRoom(x.GameEntity.GlobalPosition, occupied)).ToList())
                        {
                            if (placed >= want) break;
                            if (TryPlace(spot, Vec3.Zero, true, false, occupied, rejected)) { placed++; spots.Remove(spot); }
                        }

                        if (placed < want && side == BattleSideEnum.Defender)
                            placed += PlaceDefenderBattery(original, want - placed, all, occupied, rejected, BatteryGap);
                        else if (placed < want && TryGetPrefab(original, out _, out var root))
                        {
                            var frame = root.GetGlobalFrame();
                            float step = original is Trebuchet ? 12f : original is Ballista ? 6f : 8f;
                            placed += PlaceAttackerBattery(original, want - placed, Horizontal(frame.rotation.s),
                                -Horizontal(frame.rotation.f), step, occupied, rejected);
                        }

                        if (placed < want && side == BattleSideEnum.Defender)
                            unfilled.Add((original, want - placed));
                        SubModule.Log($"  {side} {original.GetType().Name} #{original.Id.Id}: x{Multiplier(original)} -> +{placed}/{want}");
                    }

                    // Fill remaining gaps after every defender battery had a chance to spread out.
                    int replacementBallistaTarget = 0;
                    foreach (var (weapon, count) in unfilled)
                    {
                        int added = PlaceDefenderBattery(weapon, count, all, occupied, rejected, DefenderInfillGap);
                        if (weapon is Mangonel && count > added)
                        {
                            int placedCatapults = Multiplier(weapon) - (count - added);
                            int replacementTarget = Multiplier(weapon) + 2 - placedCatapults;
                            replacementBallistaTarget += replacementTarget;
                            wanted += 2;
                            SubModule.Debug($"  defender catapult #{weapon.Id.Id}: {placedCatapults} placed, {replacementTarget} crenel ballistas requested");
                        }
                        SubModule.Debug($"  defender infill #{weapon.Id.Id}: +{added}/{count}");
                    }

                    if (replacementBallistaTarget > 0)
                    {
                        // Disabled alternatives still provide their native defender prefab, pilot and ammunition setup.
                        var ballista = all.OfType<Ballista>().Where(weapon => weapon.Side == side && weapon.GameEntity.IsValid)
                            .OrderBy(weapon => weapon is FireBallista ? 1 : 0)
                            .FirstOrDefault(weapon => TryGetPrefab(weapon, out _, out _));
                        int replacements = ballista == null || replacementBallistaTarget == 0 ? 0 :
                            PlaceInCrenels(ballista, replacementBallistaTarget, all, occupied, rejected, 0.35f, infill: true);
                        SubModule.Log($"  defender crenel ballistas replacing unplaced catapults: {replacements}/{replacementBallistaTarget}");
                    }

                    SubModule.Log($"{side}: now {CountActive(side)} ranged engines (wanted {wanted}); " +
                        (originals.Count == 0 ? "no deployed ranged engine" : $"rejected [{string.Join(", ", rejected.Select(r => $"{r.Key}={r.Value}"))}]"));
                }
                AssignStartingCrews();
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR placement: " + e);
            }
        }

        private int PlaceDefenderBattery(RangedSiegeWeapon original, int want, List<RangedSiegeWeapon> all,
            List<Footprint> occupied, Dictionary<string, int> rejected, float gap)
        {
            int placed = original is Ballista ? PlaceInCrenels(original, want, all, occupied, rejected, gap) : 0;
            if (placed < want && TryGetPrefab(original, out _, out var root))
            {
                var frame = root.GetGlobalFrame();
                var across = Horizontal(frame.rotation.s);
                var back = -Horizontal(frame.rotation.f);
                bool infill = gap < BatteryGap;
                float step = infill ? 2.5f : 5f;
                int columns = infill ? 16 : 8;
                for (int row = 0; row < 5 && placed < want; row++)
                    for (int ring = 1; ring <= columns && placed < want; ring++)
                        foreach (int direction in Directions)
                        {
                            if (placed >= want)
                                break;
                            float depth = ((row + 1) / 2) * (row % 2 == 0 ? -2.5f : 2.5f);
                            var offset = across * (direction * ring * step) + back * depth;
                            if (TryPlace(original, offset, false, false, occupied, rejected, minimumGap: gap))
                                placed++;
                        }
            }

            if (placed < want && original is Mangonel)
            {
                placed += PlaceOnDefenderPlatforms(original, want - placed, all, occupied, rejected, gap);
                if (placed < want)
                    placed += PlaceBehindWall(original, want - placed, all, occupied, rejected, gap);
            }
            return placed;
        }

        private void ReserveAssaultRoutes(List<Footprint> occupied)
        {
            var routes = Mission.ActiveMissionObjects.OfType<SiegeWeapon>()
                .Where(IsActive)
                .Select(weapon => weapon is SiegeTower tower ? tower.PathEntity :
                    weapon is BatteringRam ram ? ram.PathEntity : null)
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct();
            foreach (string name in routes)
            {
                var path = Mission.Scene.GetPathWithName(name);
                if (path == null)
                    continue;
                float length = path.GetTotalLength();
                for (float distance = 0f; distance < length; distance += 3f)
                    occupied.Add(new Footprint(path.GetFrameForDistance(distance).origin, 3f));
                occupied.Add(new Footprint(path.GetFrameForDistance(length).origin, 3f));
            }
        }

        private int PlaceAttackerBattery(RangedSiegeWeapon original, int want, Vec3 across, Vec3 back,
            float step, List<Footprint> occupied, Dictionary<string, int> rejected)
        {
            int placed = 0;
            // Prefer staggered, wider batteries, then try the tighter stock spacing in constrained scenes.
            for (int pass = 0; pass < 2 && placed < want; pass++)
            {
                float spacing = pass == 0 ? step * 1.5f : step;
                for (int row = 0; row < 4 && placed < want; row++)
                    for (int ring = 1; ring <= 8 && placed < want; ring++)
                        foreach (int direction in Directions)
                        {
                            if (placed >= want) break;
                            float lateral = (ring + (row % 2) * 0.5f) * spacing * direction;
                            float depth = row * spacing * 0.85f;
                            if (TryPlace(original, across * lateral + back * depth, false, false, occupied, rejected,
                                extraSpacing: pass == 0 ? step * 0.35f : 0f))
                                placed++;
                        }
            }
            return placed;
        }

        private void AssignStartingCrews()
        {
            var team = Mission.AttackerTeam;
            if (team == null || Mission.IsSallyOutBattle)
                return;

            var available = Mission.Agents.Where(agent => agent.Team == team && agent.IsHuman &&
                agent.IsActive() && agent.IsAIControlled && !agent.HasMount &&
                agent != team.GeneralAgent && agent.Formation != null && agent.Detachment == null &&
                !agent.InteractingWithAnyGameObject()).ToList();
            var engines = _clones.Values.Where(weapon => weapon.Side == team.Side).ToList();
            int assigned = engines.Count(weapon => SeatStartingCrew(weapon, weapon.PilotStandingPointSlotIndex, available));
            SubModule.Debug($"  starting attacker pilots: {assigned}/{engines.Count}");
            SubModule.Debug($"  clone health components: {_clones.Values.Select(w => w.DestructionComponent).Distinct().Count()}/{_clones.Count}");
        }

        private bool SeatStartingCrew(UsableMachine machine, int slot, List<Agent> available)
        {
            if (slot < 0 || slot >= machine.StandingPoints.Count)
                return false;
            var point = machine.StandingPoints[slot];
            if (point.IsDeactivated || point.HasUser || point.HasAIMovingTo)
                return false;

            var position = point.GameEntity.GlobalPosition;
            var agent = available.Where(candidate => !point.IsDisabledForAgent(candidate))
                .OrderBy(candidate => candidate.Position.DistanceSquared(position)).FirstOrDefault();
            if (agent == null)
                return false;

            available.Remove(agent);
            if (!agent.Formation.Detachments.Contains(machine))
                agent.Formation.JoinDetachment(machine);
            machine.AddAgentAtSlotIndex(agent, slot);
            agent.TeleportToPosition(position);
            agent.UseGameObject(point);
            return point.UserAgent == agent;
        }

        private int PlaceOnDefenderPlatforms(RangedSiegeWeapon original, int want, List<RangedSiegeWeapon> all,
            List<Footprint> occupied, Dictionary<string, int> rejected, float gap)
        {
            var attackers = all.Where(weapon => weapon.Side == BattleSideEnum.Attacker && IsActive(weapon)).ToList();
            if (attackers.Count == 0 || !TryGetPrefab(original, out _, out var root))
                return 0;

            var enemy = attackers.Aggregate(Vec3.Zero, (sum, weapon) => sum + weapon.GameEntity.GlobalPosition) *
                (1f / attackers.Count);
            var origin = original.GameEntity.GlobalPosition;
            var frame = root.GetGlobalFrame();
            var lateral = Horizontal(frame.rotation.s);
            var forward = Horizontal(frame.rotation.f);
            var anchors = all.Where(weapon => weapon.Side == BattleSideEnum.Defender && weapon.GameEntity.IsValid)
                .Select(weapon => weapon.GameEntity.GlobalPosition)
                .Concat(Mission.Scene.FindEntitiesWithTag("archer_position").Select(entity => entity.GlobalPosition))
                .OrderByDescending(point => BatteryRoom(point, occupied))
                .ThenBy(point => point.DistanceSquared(origin));
            var visited = new HashSet<(int, int, int)>();
            int placed = 0;
            foreach (var anchor in anchors.Take(96))
            {
                foreach (var shift in new[] { Vec3.Zero, 4f * lateral, -4f * lateral, 4f * forward, -4f * forward })
                {
                    if (placed >= want)
                        return placed;
                    var candidate = anchor + shift;
                    if (!visited.Add(((int)Math.Round(candidate.x), (int)Math.Round(candidate.y), (int)Math.Round(candidate.z))) ||
                        !TryFindSurface(candidate, WeakGameEntity.Invalid, 1.8f, out float deck))
                        continue;
                    candidate.z = deck;
                    var direction = Horizontal(enemy - candidate);
                    if (!SeesOverWall(candidate, candidate, direction) || !HasOpenThrowArc(candidate, direction))
                        continue;
                    // turn the clone to face the enemy (the projectile leaves opposite the operator axis)
                    float yaw = SignedAngle(-forward, direction);
                    var test = frame.rotation;
                    test.RotateAboutUp(yaw);
                    if (Horizontal(-test.f).AsVec2.DotProduct(direction.AsVec2) < 0.9f)
                        yaw = -yaw;
                    if (TryPlace(original, candidate - origin, false, false, occupied, rejected, yaw, anyDeckHeight: true, minimumGap: gap))
                        placed++;
                }
            }
            return placed;
        }

        private int PlaceBehindWall(RangedSiegeWeapon original, int want, List<RangedSiegeWeapon> all,
            List<Footprint> occupied, Dictionary<string, int> rejected, float gap)
        {
            var basePos = original.GameEntity.GlobalPosition;
            var attackers = all.Where(w => w.Side == BattleSideEnum.Attacker && IsActive(w)).ToList();
            Vec3 inward;
            if (attackers.Count > 0)
            {
                var c = attackers.Aggregate(Vec3.Zero, (a, w) => a + w.GameEntity.GlobalPosition) * (1f / attackers.Count);
                inward = Horizontal(basePos - c);
            }
            else if (TryGetPrefab(original, out _, out var r))
                inward = -Horizontal(r.GetGlobalFrame().rotation.f);
            else
                return 0;
            var lateralDir = new Vec3(-inward.y, inward.x, 0f);
            int placed = 0;
            for (float d = 10f; d <= 46f && placed < want; d += 4f)
                foreach (float lateral in new[] { 0f, 7f, -7f, 14f, -14f, 21f, -21f })
                {
                    if (placed >= want) break;
                    var probe = basePos + inward * d + lateralDir * lateral;
                    if (!TryFindSurface(probe, WeakGameEntity.Invalid, 40f, out float ground))
                        continue;
                    if (!SeesOverWall(new Vec3(probe.AsVec2, ground), basePos, -inward))
                    {
                        Reject(rejected, "behind wall: no line of sight", probe);
                        continue;
                    }
                    var offset = new Vec3(probe.AsVec2, basePos.z) - basePos;
                    if (TryPlace(original, offset, false, true, occupied, rejected, minimumGap: gap))
                        placed++;
                }
            return placed;
        }

        private int PlaceInCrenels(RangedSiegeWeapon original, int want, List<RangedSiegeWeapon> all,
            List<Footprint> occupied, Dictionary<string, int> rejected, float gap, bool infill = false)
        {
            var attackers = all.Where(w => w.Side == BattleSideEnum.Attacker && IsActive(w)).ToList();
            if (attackers.Count == 0 || !TryGetPrefab(original, out _, out var root))
                return 0;
            var enemy = attackers.Aggregate(Vec3.Zero, (a, w) => a + w.GameEntity.GlobalPosition) * (1f / attackers.Count);
            var rootFrame = root.GetGlobalFrame();
            var basePos = original.GameEntity.GlobalPosition;
            var f0 = Horizontal(rootFrame.rotation.f);
            // the projectile leaves opposite the operator axis
            var facing = -f0;

            // start points that are surely on walls/towers: every designer-placed defender engine spot (used or not),
            // then the defender AI's archer spots; the wall-top checks below reject anything else
            var anchors = all.Where(w => w.Side == BattleSideEnum.Defender && w.GameEntity.IsValid)
                .Select(w => w.GameEntity.GetGlobalFrame())
                .Concat(Mission.Scene.FindEntitiesWithTag("archer_position").Select(e => e.GetGlobalFrame()))
                .Concat(Mission.ActiveMissionObjects.OfType<WallSegment>().Where(wall => wall.WaitPosition != null)
                    .Select(wall => wall.WaitPosition.GameEntity.GetGlobalFrame()))
                .OrderByDescending(fr => BatteryRoom(fr.origin, occupied))
                .ThenBy(fr => fr.origin.DistanceSquared(basePos))
                .ToList();

            if (infill)
            {
                // Use elevated walkable faces to seed the gaps between the scene's archer markers.
                var seeds = anchors.Select(frame => frame.origin).ToArray();
                var cells = new HashSet<(int, int, int)>();
                var scene = Mission.Scene;
                var extra = new List<MatrixFrame>();
                for (int index = 0, count = scene.GetNavMeshFaceCount(); index < count; index++)
                {
                    var point = Vec3.Zero;
                    scene.GetNavMeshCenterPosition(index, ref point);
                    if (!Mission.IsPositionInsideBoundaries(point.AsVec2) || !seeds.Any(seed =>
                        Math.Abs(seed.z - point.z) <= 7f && seed.AsVec2.DistanceSquared(point.AsVec2) <= 1600f) ||
                        !cells.Add(((int)Math.Floor(point.x / 9f), (int)Math.Floor(point.y / 9f),
                            (int)Math.Round(point.z / 3f))))
                        continue;
                    extra.Add(new MatrixFrame(rootFrame.rotation, point));
                }
                anchors.AddRange(extra.OrderByDescending(frame => BatteryRoom(frame.origin, occupied)).Take(90));
            }

            float grid = infill ? 0.85f : 1.5f;
            int span = infill ? 17 : 9;
            float[] setbacks = infill ? new[] { 1.5f, 1.15f, 1.85f, 2.25f, 0.95f, 2.6f } : new[] { 1.5f };
            int placed = 0, anchorsUsed = 0, noDeck = 0, merlon = 0, notWall = 0, tried = 0;
            var seen = new HashSet<(int X, int Y, int Height)>();
            foreach (var anchor in anchors)
            {
                if (placed >= want) break;
                // compare against the walkway under the anchor, not the anchor's own pivot height
                if (!TryFindSurface(anchor.origin, WeakGameEntity.Invalid, 3f, out float anchorDeck))
                    continue;
                anchorsUsed++;
                var toEnemy = Horizontal(enemy - anchor.origin);
                // a 1.5 m grid on the walkway around the anchor; each point is tested on its own (no guessed wall direction)
                for (int gx = -span; gx <= span && placed < want; gx++)
                    for (int gy = -span; gy <= span && placed < want; gy++)
                    {
                        var q = new Vec3(anchor.origin.x + gx * grid, anchor.origin.y + gy * grid, anchorDeck);
                        var key = ((int)Math.Round(q.x / grid), (int)Math.Round(q.y / grid), (int)Math.Round(anchorDeck));
                        if (!seen.Add(key)) continue;
                        if (!TryFindSurface(q, WeakGameEntity.Invalid, 1.5f, out float deck) || Math.Abs(deck - anchorDeck) > 0.6f)
                        { noDeck++; continue; }
                        q.z = deck;
                        if (!TryCrenelAt(q, toEnemy, out var outward, out float parapet, ref merlon, ref notWall, infill))
                            continue;
                        tried++;
                        // stand just behind the parapet, facing out through the gap
                        float yaw = SignedAngle(facing, outward);
                        // make sure the engine's rotation convention really turns the facing axis onto "outward"
                        var test = rootFrame.rotation;
                        test.RotateAboutUp(yaw);
                        var turned = Horizontal(-test.f);
                        if (turned.AsVec2.DotProduct(outward.AsVec2) < 0.9f)
                            yaw = -yaw;
                        foreach (float setback in setbacks)
                        {
                            var c = q + outward * (parapet - setback);
                            var offset = c - basePos;
                            if (!TryPlace(original, offset, false, false, occupied, rejected, yaw,
                                anyDeckHeight: true, minimumGap: gap, compactCrenel: infill))
                                continue;
                            placed++;
                            SubModule.Debug($"    crenel ballista at {c}");
                            break;
                        }
                    }
            }
            SubModule.Debug($"    crenels: anchors={anchors.Count} used={anchorsUsed} noDeck={noDeck} merlon={merlon} notWall={notWall} tried={tried} placed={placed}");
            return placed;
        }

        // q (on a walkway) sits right behind a crenel if, in some direction roughly toward the enemy:
        // the parapet base is within 2.5 m, the bolt line at shoulder height is open, a merlon flanks the gap,
        // and the ground just beyond is far below (so it is a wall top, not a courtyard).
        private bool TryCrenelAt(Vec3 q, Vec3 toEnemy, out Vec3 outward, out float parapet, ref int merlon, ref int notWall, bool fullWall = false)
        {
            outward = Vec3.Zero;
            parapet = 0f;
            foreach (float deg in fullWall ? FullWallAngles : FrontWallAngles)
            {
                float a = deg * (float)Math.PI / 180f;
                var d = new Vec3(toEnemy.x * (float)Math.Cos(a) - toEnemy.y * (float)Math.Sin(a),
                                 toEnemy.x * (float)Math.Sin(a) + toEnemy.y * (float)Math.Cos(a), 0f);
                var side = new Vec3(-d.y, d.x, 0f);
                if (!Mission.Scene.RayCastForClosestEntityOrTerrain(q + Up * 0.4f, q + Up * 0.4f + d * 2.5f, out float sill, 0.05f,
                        BodyFlags.CommonCollisionExcludeFlagsForCombat))
                    continue; // no parapet right in front
                if (HasObstruction(q + Up * 1.4f, q + Up * 1.3f + d * 6f))
                { merlon++; continue; } // a merlon, not a gap
                if (!HasObstruction(q + side * 1.4f + Up * 1.4f, q + side * 1.4f + Up * 1.3f + d * 2.5f) &&
                    !HasObstruction(q - side * 1.4f + Up * 1.4f, q - side * 1.4f + Up * 1.3f + d * 2.5f))
                { notWall++; continue; }
                var outside = q + d * (sill + 2f);
                if (!TryFindSurface(new Vec3(outside.AsVec2, q.z), WeakGameEntity.Invalid, 40f, out float outsideZ) || q.z - outsideZ < 3.5f)
                { notWall++; continue; }
                outward = d;
                parapet = sill;
                return true;
            }
            return false;
        }

        private static readonly float[] FrontWallAngles = { 0f, 25f, -25f, 50f, -50f };
        private static readonly float[] FullWallAngles =
            { 0f, 15f, -15f, 30f, -30f, 45f, -45f, 65f, -65f, 90f, -90f, 120f, -120f, 150f, -150f, 180f };

        private static float SignedAngle(Vec3 from, Vec3 to) =>
            (float)Math.Atan2(from.x * to.y - from.y * to.x, from.x * to.x + from.y * to.y);

        // The AI only fires when a straight ray to the target is clear (RangedSiegeWeapon.CanShootAtAgent),
        // so a ground mangonel is only useful if it can see past the wall into the field.
        private bool SeesOverWall(Vec3 ground, Vec3 wallPos, Vec3 outward)
        {
            var eye = ground + Up * 4.5f;
            foreach (float d in new[] { 60f, 110f, 160f })
            {
                var far = wallPos + outward * d;
                if (!TryFindSurface(far, WeakGameEntity.Invalid, 80f, out float z))
                    continue;
                if (!HasObstruction(eye, new Vec3(far.AsVec2, z + 1.5f)))
                    return true;
            }
            return false;
        }

        // A mangonel needs open sky above and no wall right in front, or its arm and stone hit the tower/parapet.
        private bool HasOpenThrowArc(Vec3 pos, Vec3 direction)
        {
            if (HasObstruction(pos + Up * 1.5f, pos + Up * 14f))
                return false; // roof or arch overhead
            foreach (float h in new[] { 2.5f, 4f, 6f })
                if (HasObstruction(pos + Up * h, pos + Up * (h + 1.5f) + direction * 9f))
                    return false; // tower wall / parapet face right in front
            return true;
        }

        internal static bool TryGetPrefab(SiegeWeapon weapon, out string prefab, out WeakGameEntity root)
        {
            root = weapon.GameEntity;
            for (int depth = 0; root.IsValid && depth < 3; depth++, root = root.Parent)
            {
                if (GameEntity.PrefabExists(root.Name))
                {
                    prefab = root.Name;
                    return true;
                }
            }
            prefab = null;
            return false;
        }

        private bool TryPlace(RangedSiegeWeapon source, Vec3 offset, bool authored, bool ground,
            List<Footprint> occupied, Dictionary<string, int> rejected, float yaw = 0f, bool anyDeckHeight = false, float extraSpacing = 0f, float minimumGap = BatteryGap, bool compactCrenel = false)
        {
            if (!TryGetPrefab(source, out string prefab, out var sourceRoot))
                return Reject(rejected, "missing prefab", source.GameEntity.GlobalPosition);

            var frame = sourceRoot.GetGlobalFrame();
            var sourceFrame = frame;
            if (yaw != 0f)
                frame.rotation.RotateAboutUp(yaw);
            var center = source.GameEntity.GlobalPosition + offset;
            if (!Mission.IsPositionInsideBoundaries(center.AsVec2))
                return Reject(rejected, "outside mission", center);

            float radius = compactCrenel ? 1.65f : Clearance(source);
            if (occupied.Any(w => w.Overlaps(center, radius + (w.IsBattery ? Math.Max(minimumGap, extraSpacing) : 0f))))
                return Reject(rejected, "occupied", center);

            if (source.PilotStandingPoint == null)
                return Reject(rejected, "missing pilot point", center);

            var pilotStart = source.PilotStandingPoint.GameEntity.GlobalPosition;
            if (!authored && !TryFitSurface(source, sourceRoot, ref frame, ref offset, ground, anyDeckHeight, out string reason))
                return Reject(rejected, reason, center);

            center = source.GameEntity.GlobalPosition + offset;
            if (occupied.Any(w => w.Overlaps(center, radius + (w.IsBattery ? Math.Max(minimumGap, extraSpacing) : 0f))))
                return Reject(rejected, "occupied at resolved height", center);

            var placedFrame = frame;
            placedFrame.origin = sourceFrame.origin + offset;
            var pilot = placedFrame.TransformToParent(sourceFrame.TransformToLocal(pilotStart));
            var destination = new WorldPosition(Mission.Scene, pilot);
            if (destination.GetNavMesh() == UIntPtr.Zero || !(Math.Abs(destination.GetNavMeshZ() - pilot.z) <= 0.9f))
                return Reject(rejected, "pilot has no navmesh at this height", center);

            if (!authored)
            {
                var start = new WorldPosition(Mission.Scene, pilotStart);
                if ((start.GetNavMesh() == UIntPtr.Zero || !Mission.Scene.DoesPathExistBetweenPositions(start, destination)) &&
                    (!compactCrenel || !HasDefenderCrewPath(destination, pilot)))
                    return Reject(rejected, "no crew path", center);
            }

            frame.origin += offset;
            GameEntity instance = null;
            bool ammoFits = true;
            Vec3? ammoPosition = null;
            center = source.GameEntity.GlobalPosition + offset;
            Mission.CreateMissionObjectFromPrefab(prefab, frame, false, 0f, entity =>
            {
                instance = entity;
                ammoFits = TryPlaceAmmoPile(entity, source, center, frame, destination, occupied, out ammoPosition);
            });
            if (instance == null)
                return Reject(rejected, "instantiation failed", center);
            if (!ammoFits)
            {
                instance.Remove(0);
                return Reject(rejected, "no supported ammo pile location with crew access", center);
            }

            var clone = Mission.ActiveMissionObjects.OfType<RangedSiegeWeapon>()
                .FirstOrDefault(w => w.GameEntity.Root == instance.WeakEntity && w.GetType() == source.GetType());
            if (clone == null || !IsActive(clone) || clone.Side != source.Side)
            {
                instance.Remove(0);
                return Reject(rejected, "spawned weapon failed validation", center);
            }

            if (clone is Ballista ballista && !HasBallistaFireLane(ballista))
            {
                instance.Remove(0);
                return Reject(rejected, "ballista firing lane obstructed", center);
            }

            clone.DestructionComponent.MaxHitPoint = clone.GetSiegeEngineType().BaseHitPoints;
            clone.DestructionComponent.HitPoint = clone.DestructionComponent.MaxHitPoint;
            clone.AfterMissionStart();
            clone.OnDeploymentFinished();

            occupied.Add(new Footprint(clone.GameEntity.GlobalPosition, radius, isBattery: true));
            if (ammoPosition.HasValue)
            {
                occupied.Add(new Footprint(ammoPosition.Value, 0.65f));
                SubModule.Debug($"  ammo {source.Side} #{clone.Id.Id} at {ammoPosition.Value}");
            }
            _clones.Add(clone.GameEntity.Root, clone);
            SubModule.Debug($"  +{source.Side} #{clone.Id.Id} {prefab} at {clone.GameEntity.GlobalPosition} [{(authored ? "authored slot" : "validated surface")}]");
            return true;
        }


        private bool HasDefenderCrewPath(WorldPosition destination, Vec3 pilot)
        {
            var team = Mission.DefenderTeam;
            return team != null && Mission.Agents.Where(agent => agent.Team == team && agent.IsHuman && agent.IsActive())
                .OrderBy(agent => agent.Position.DistanceSquared(pilot)).Take(12).Any(agent =>
                {
                    var start = agent.GetWorldPosition();
                    return start.GetNavMesh() != UIntPtr.Zero && Mission.Scene.DoesPathExistBetweenPositions(start, destination);
                });
        }

        private bool HasBallistaFireLane(Ballista ballista)
        {
            var root = ballista.GameEntity.Root;
            var children = new List<WeakGameEntity>();
            ballista.GameEntity.GetChildrenRecursive(ref children);
            var marker = children.FirstOrDefault(child => child.Name == "projectile_leaving_position");
            var frame = ballista.GameEntity.GetGlobalFrame();
            var muzzle = marker.IsValid ? marker.GlobalPosition : frame.origin + Up * 1.4f;
            // The projectile points away from the operator (opposite the weapon's forward axis).
            var forward = -Horizontal(frame.rotation.f);
            var across = Horizontal(frame.rotation.s);
            foreach (float lateral in FireLaneOffsets)
            {
                foreach (float range in FireLaneRanges)
                {
                    var target = muzzle + forward * range + across * (lateral * range);
                    if (!Mission.IsPositionInsideBoundaries(target.AsVec2))
                        continue;
                    if (TryFindSurface(target, root, 18f, out float ground))
                        target.z = ground + 1.5f;
                    if (!Mission.Scene.RayCastForClosestEntityOrTerrainIgnoreEntity(muzzle, target, root,
                        out _, out _, 0.08f, BodyFlags.CommonCollisionExcludeFlagsForMissile))
                        return true;
                }
            }

            return false;
        }

        private static readonly float[] FireLaneOffsets = { 0f, -0.35f, 0.35f };
        private static readonly float[] FireLaneRanges = { 20f, 40f, 60f };

        private void RelocateObstructedBallista(Ballista weapon, List<Footprint> occupied)
        {
            if (weapon.PilotStandingPoint == null || weapon.UserCountIncludingInStruckAction != 0 ||
                !TryGetPrefab(weapon, out _, out var root) || HasBallistaFireLane(weapon))
                return;

            var frame = root.GetGlobalFrame();
            var center = weapon.GameEntity.GlobalPosition;
            var pilot = weapon.PilotStandingPoint.GameEntity.GlobalPosition;
            var start = new WorldPosition(Mission.Scene, pilot);
            if (start.GetNavMesh() == UIntPtr.Zero)
                return;

            float radius = Clearance(weapon);
            int footprint = occupied.FindIndex(item => item.IsAt(center));
            if (footprint < 0)
                return;

            var otherFootprints = occupied.Where((_, index) => index != footprint).ToList();
            var entity = GameEntity.CreateFromWeakEntity(root);
            var across = Horizontal(frame.rotation.s);
            for (int step = 1; step <= 4; step++)
            {
                foreach (int direction in Directions)
                {
                    var offset = across * (direction * step * 2f);
                    var candidate = frame;
                    if (!TryFitSurface(weapon, root, ref candidate, ref offset, false, false, out _))
                        continue;

                    var position = center + offset;
                    if (!Mission.IsPositionInsideBoundaries(position.AsVec2) ||
                        otherFootprints.Any(item => item.Overlaps(position, radius + (item.IsBattery ? BatteryGap : 0f))))
                        continue;

                    candidate.origin += offset;
                    var targetPilot = candidate.TransformToParent(frame.TransformToLocal(pilot));
                    var destination = new WorldPosition(Mission.Scene, targetPilot);
                    if (destination.GetNavMesh() == UIntPtr.Zero ||
                        Math.Abs(destination.GetNavMeshZ() - targetPilot.z) > 0.9f ||
                        !Mission.Scene.DoesPathExistBetweenPositions(start, destination))
                        continue;

                    root.SetGlobalFrame(candidate);
                    bool accepted = false;
                    Vec3? ammoPosition = null;
                    try
                    {
                        accepted = HasBallistaFireLane(weapon) &&
                            TryPlaceAmmoPile(entity, weapon, position, candidate, destination, otherFootprints, out ammoPosition);
                    }
                    finally
                    {
                        if (!accepted)
                            root.SetGlobalFrame(frame);
                    }

                    if (accepted)
                    {
                        occupied[footprint] = new Footprint(position, radius, isBattery: true);
                        if (ammoPosition.HasValue)
                            occupied.Add(new Footprint(ammoPosition.Value, 0.65f));
                        SubModule.Log($"  {weapon.Side} {weapon.GetType().Name} #{weapon.Id.Id}: relocated for clear fire lane");
                        return;
                    }
                }
            }

            SubModule.Debug($"  {weapon.Side} {weapon.GetType().Name} #{weapon.Id.Id}: no usable relocation for obstructed fire lane");
        }

        private bool TryPlaceAmmoPile(GameEntity instance, RangedSiegeWeapon template, Vec3 center,
            MatrixFrame frame, WorldPosition pilot, List<Footprint> occupied, out Vec3? position)
        {
            position = null;
            var children = new List<GameEntity>();
            instance.GetChildrenRecursive(ref children);
            var pile = children.FirstOrDefault(child => child.Name == "projectile_pile");
            if (pile == null)
                return true;

            var initialFrame = pile.GetGlobalFrame();
            var pileChildren = new List<GameEntity>();
            pile.GetChildrenRecursive(ref pileChildren);
            var pickupPoints = pileChildren.Where(child => child.HasTag(template.AmmoPickUpTag))
                .Select(child => child.GlobalPosition)
                .ToList();
            var scene = Mission.Scene;
            var across = Horizontal(frame.rotation.s);
            var back = -Horizontal(frame.rotation.f);
            var origin = initialFrame.origin;
            var ignore = instance.WeakEntity;
            if (!TryFindSurface(frame.origin, ignore, 1f, out float platform))
                return false;

            var suggestions = new List<Vec3> { origin };
            for (int row = 0; row <= 4; row++)
            {
                foreach (int direction in Directions)
                {
                    suggestions.Add(center + back * (2.6f + row * 0.8f) + across * (direction * 2.0f));
                    suggestions.Add(center + back * (row * 0.8f) + across * (direction * 2.7f));
                }
            }

            foreach (var candidate in suggestions)
            {
                const float pileRadius = 0.65f;
                if (candidate.AsVec2.DistanceSquared(center.AsVec2) < 5f ||
                    occupied.Any(w => w.Overlaps(candidate, pileRadius)) ||
                    !TryFindSurface(new Vec3(candidate.AsVec2, platform), ignore, 0.8f, out float ground) ||
                    Math.Abs(ground - platform) > 0.45f)
                    continue;

                var target = new Vec3(candidate.AsVec2, ground + 0.03f);
                if (!AmmoPileIsSupported(target, ignore, pileRadius))
                    continue;

                var movement = target - origin;
                if (pickupPoints.Count > 0 && !pickupPoints.Any(point => HasAmmoAccess(point + movement, pilot)))
                    continue;

                initialFrame.origin = target;
                pile.SetGlobalFrame(initialFrame);
                position = target;
                return true;
            }

            return false;
        }

        private bool AmmoPileIsSupported(Vec3 center, WeakGameEntity ignore, float radius)
        {
            foreach (int x in Directions)
            {
                foreach (int y in Directions)
                {
                    var corner = center + new Vec3(x * radius, y * radius, 0f);
                    if (!TryFindSurface(corner, ignore, 0.55f, out float height) || Math.Abs(height - center.z) > 0.25f)
                        return false;
                }
            }

            return true;
        }

        private bool HasAmmoAccess(Vec3 point, WorldPosition pilot)
        {
            var access = new WorldPosition(Mission.Scene, point);
            return access.GetNavMesh() != UIntPtr.Zero && Math.Abs(access.GetNavMeshZ() - point.z) <= 0.9f &&
                Mission.Scene.DoesPathExistBetweenPositions(pilot, access);
        }
        private bool TryFitSurface(RangedSiegeWeapon weapon, WeakGameEntity sourceRoot, ref MatrixFrame frame,
            ref Vec3 offset, bool groundMode, bool anyDeckHeight, out string reason)
        {
            Vec3 origin = frame.origin;
            bool wall = weapon.Side == BattleSideEnum.Defender && !groundMode;
            float reach = groundMode ? 40f : wall ? 1.8f : 3f;
            Vec3 center = origin + offset;
            if (!TryFindSurface(origin, sourceRoot, 1f, out float sourceHeight) ||
                !TryFindSurface(center, WeakGameEntity.Invalid, reach, out float ground) ||
                (!groundMode && !anyDeckHeight && Math.Abs(ground - sourceHeight) > reach))
            {
                reason = groundMode ? "behind wall: no ground" : wall ? "no wall deck at source height" : "ground height";
                return false;
            }

            float halfWidth = weapon is Ballista ? 1.1f : weapon is Trebuchet ? 2.3f : 1.55f;
            float halfLength = weapon is Ballista ? 1.45f : weapon is Trebuchet ? 3f : 1.8f;
            if (anyDeckHeight && weapon is Ballista)
                halfLength *= 0.7f; // crenel ballista: its nose overhangs the parapet sill, only the legs need deck
            var across = Horizontal(frame.rotation.s) * halfWidth;
            var forward = Horizontal(frame.rotation.f) * halfLength;
            center.z = ground;
            float tolerance = anyDeckHeight && weapon is Ballista ? 0.4f : wall ? 0.28f : 0.55f;
            var heights = new float[4];
            int cornerIndex = 0;
            foreach (int x in Directions)
                foreach (int y in Directions)
                {
                    var corner = center + across * x + forward * y;
                    if (!TryFindSurface(corner, WeakGameEntity.Invalid, 1f, out heights[cornerIndex++]))
                    {
                        reason = wall ? "wall deck edge or obstruction" : "missing ground support";
                        return false;
                    }
                }

            if (heights.Any(height => Math.Abs(height - ground) > tolerance))
            {
                // A broad slope can support the chassis after rotating it. Steps, rocks and wall
                // edges cannot: all four corners must agree with a single shallow plane.
                float mean = heights.Average();
                float acrossRise = (heights[0] + heights[1] - heights[2] - heights[3]) * 0.25f;
                float forwardRise = (heights[0] + heights[2] - heights[1] - heights[3]) * 0.25f;
                float slopeSquared = acrossRise * acrossRise / (halfWidth * halfWidth) +
                    forwardRise * forwardRise / (halfLength * halfLength);
                if (wall || Math.Abs(mean - ground) > 0.18f || slopeSquared > 0.055f ||
                    Math.Abs(heights[0] + heights[3] - heights[1] - heights[2]) > 0.28f)
                {
                    reason = wall ? "wall deck edge or obstruction" : "uneven footprint";
                    return false;
                }

                var sideAxis = (across + Up * acrossRise).NormalizedCopy();
                var frontAxis = (forward + Up * forwardRise).NormalizedCopy();
                var normal = Vec3.CrossProduct(sideAxis, frontAxis).NormalizedCopy();
                frontAxis = Vec3.CrossProduct(normal, sideAxis).NormalizedCopy();
                var scale = frame.rotation.GetScaleVector();
                frame.rotation = new Mat3(sideAxis * scale.x, frontAxis * scale.y, normal * scale.z);
                ground = mean;
                center.z = mean;
            }

            var clearanceCenter = center + Up * 0.85f;
            if (HasObstruction(clearanceCenter - across, clearanceCenter + across) ||
                HasObstruction(clearanceCenter - forward, clearanceCenter + forward))
            {
                reason = "blocked footprint";
                return false;
            }

            offset.z = ground - sourceHeight;
            reason = null;
            return true;
        }

        private bool TryFindSurface(Vec3 position, WeakGameEntity ignore, float reach, out float height)
        {
            var top = position + Up * reach;
            bool hit = Mission.Scene.RayCastForClosestEntityOrTerrainIgnoreEntity(top, position - Up * reach,
                ignore, out float distance, out _, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForCombat);
            height = top.z - distance;
            return hit && !float.IsNaN(height);
        }

        private bool HasObstruction(Vec3 from, Vec3 to) =>
            Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float _, 0.12f,
                BodyFlags.CommonCollisionExcludeFlagsForCombat);

        private static Vec3 Horizontal(Vec3 direction)
        {
            direction.z = 0f;
            return direction.NormalizedCopy();
        }

        private static float Clearance(SiegeWeapon weapon)
        {
            if (weapon is Ballista)
                return 2.4f;
            if (weapon is Trebuchet)
                return 5f;
            return weapon is RangedSiegeWeapon ? 3.1f : 4.5f;
        }

        private static bool Reject(Dictionary<string, int> rejected, string reason, Vec3 center)
        {
            rejected.TryGetValue(reason, out int count);
            rejected[reason] = count + 1;
            SubModule.Debug($"  reject {reason} at {center}");
            return false;
        }

        private static float BatteryRoom(Vec3 point, List<Footprint> occupied)
        {
            float closest = float.MaxValue;
            foreach (var footprint in occupied)
                if (footprint.IsBattery)
                    closest = Math.Min(closest, footprint.DistanceSquaredTo(point));
            return closest;
        }

        private readonly struct Footprint
        {
            private readonly Vec3 _center;
            private readonly float _radius;
            public bool IsBattery { get; }

            public Footprint(Vec3 center, float radius, bool isBattery = false)
            {
                _center = center;
                _radius = radius;
                IsBattery = isBattery;
            }

            public float DistanceSquaredTo(Vec3 point) => _center.AsVec2.DistanceSquared(point.AsVec2);

            public bool IsAt(Vec3 center) => _center.DistanceSquared(center) < 0.0001f;
            public bool Overlaps(Vec3 center, float radius)
            {
                float clearance = _radius + radius;
                return Math.Abs(_center.z - center.z) < 4f &&
                    _center.AsVec2.DistanceSquared(center.AsVec2) < clearance * clearance;
            }
        }
    }
}





