using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ViewModelCollection.HUD.FormationMarker;

namespace SiegeEngineMultiplier
{
    internal sealed class SiegeEngineMarkers : MissionLogic
    {
        private const string NativeView = "TaleWorlds.MountAndBlade.GauntletUI.Mission.Singleplayer.MissionGauntletSiegeEngineMarker";
        private MissionBehavior _view;
        private FieldInfo _weapons;
        private FieldInfo _viewModel;
        private float _nextRefresh;

        public override void OnAfterDeploymentFinished()
        {
            _view = Mission.MissionBehaviors.FirstOrDefault(behavior => behavior.GetType().FullName == NativeView);
            if (_view == null)
            {
                SubModule.Debug("  native siege overlay view unavailable");
                return;
            }

            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            _weapons = _view.GetType().GetField("_siegeEngines", fields);
            _viewModel = _view.GetType().GetField("_dataSource", fields);
            if (_weapons == null || _viewModel == null)
            {
                SubModule.Log("Native siege marker view fields unavailable.");
                _view = null;
                return;
            }

            Refresh();
        }

        public override void OnMissionTick(float dt)
        {
            if (_view == null || Mission.CurrentTime < _nextRefresh)
                return;
            _nextRefresh = Mission.CurrentTime + 0.5f;
            Refresh();
        }

        private void Refresh()
        {
            if (!(_weapons.GetValue(_view) is List<SiegeWeapon> weapons))
                return;

            var added = Mission.ActiveMissionObjects.OfType<SiegeWeapon>()
                .Where(weapon => weapon.Side != BattleSideEnum.None && weapon.DestructionComponent != null &&
                    !weapon.IsDestroyed && !weapon.IsDeactivated && !weapon.IsDisabled && !weapons.Contains(weapon))
                .ToList();
            if (added.Count == 0)
                return;

            weapons.AddRange(added);
            if (_viewModel.GetValue(_view) is MissionSiegeEngineMarkerVM model && model.IsInitialized)
                model.InitializeWith(weapons);
            SubModule.Debug($"  native siege overlay: added {added.Count} markers; tracking {weapons.Count} engines");
        }
    }
}
