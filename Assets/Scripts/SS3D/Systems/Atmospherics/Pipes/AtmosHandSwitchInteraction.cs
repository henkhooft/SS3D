using SS3D.Interactions;
using SS3D.Interactions.Extensions;
using SS3D.Interactions.Interfaces;
using UnityEngine;

namespace SS3D.Systems.Atmospherics.Pipes
{
    /// <summary>
    /// "Turn on" / "Turn off" on a pump, filter or mixer without its panel, /tg/'s ctrl-click switch. The server checks
    /// the clicker's ID for Engineering access (<see cref="AtmosPortControllerBase.ServerTrySwitch"/>), as the emitter's
    /// lock does.
    /// </summary>
    public sealed class AtmosHandSwitchInteraction : IUseInteraction
    {
        private readonly AtmosPortControllerBase _device;

        public AtmosHandSwitchInteraction(AtmosPortControllerBase device)
        {
            _device = device;
        }

        // World-device band, under the panel (a plain click still opens it): the switch sits in the radial menu.
        public int Priority => 15;

        public string GetName(InteractionEvent e) => _device != null && _device.GetState() ? "Turn off" : "Turn on";

        public string GetGenericName() => "AtmosHandSwitch";

        public Sprite GetIcon(InteractionEvent e) => InteractionIconLookup.Power;

        public bool CanInteract(InteractionEvent e) =>
            _device != null
            && e.Source?.GameObject != null
            && InteractionExtensions.RangeCheck(e);

        public bool Start(InteractionEvent e, InteractionReference reference)
        {
            if (CanInteract(e))
                _device.ServerTrySwitch(e.Source.GameObject);

            return false;
        }
    }
}
