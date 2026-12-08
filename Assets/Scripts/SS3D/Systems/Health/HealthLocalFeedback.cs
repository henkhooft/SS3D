using SS3D.Core;
using SS3D.Systems.Audio;
using SS3D.Systems.Entities;
using SS3D.Systems.ScreenEffects;
using SS3D.Systems.Screens;

namespace SS3D.Systems.Health
{
    /// <summary>
    /// Client: what one <see cref="HumanHealthController"/> shows and plays to the player whose mind owns it. Drives the
    /// screen effects and personal audio from the snapshot, plays the hit flash and view kick, and remembers whether it is
    /// the body driving them, so only that body clears them. The controller delegates to it.
    /// </summary>
    internal sealed class HealthLocalFeedback
    {
        private bool _drivingLocalPresentation;

        public void ApplyScreenEffectsFromSnapshot(Entity entity, HealthSnapshot snapshot)
        {
            if (!IsLocalOwnerMind(entity))
            {
                return;
            }

            _drivingLocalPresentation = true;
            ScreenEffectsSubSystem effects = SubSystems.Get<ScreenEffectsSubSystem>();
            PersonalAudioSubSystem personalAudio = SubSystems.Get<PersonalAudioSubSystem>();
            if (snapshot.State == HealthState.Dead)
            {
                HealthScreenEffectMapper.Clear(effects);
                AtmosScreenEffectMapper.Clear(effects);
                HealthPersonalAudioMapper.Clear(personalAudio);
                return;
            }

            HealthScreenEffectMapper.Apply(snapshot, effects);
            AtmosScreenEffectMapper.Apply(snapshot.Environment, effects);
            HealthPersonalAudioMapper.Apply(snapshot, personalAudio);
        }

        public void ClearScreenEffectsIfDriving()
        {
            if (!_drivingLocalPresentation)
            {
                return;
            }

            _drivingLocalPresentation = false;
            ScreenEffectsSubSystem effects = SubSystems.Get<ScreenEffectsSubSystem>();
            HealthScreenEffectMapper.Clear(effects);
            AtmosScreenEffectMapper.Clear(effects);
            HealthPersonalAudioMapper.Clear(SubSystems.Get<PersonalAudioSubSystem>());
        }

        /// <summary>The local owner's hit flash and view kick, once <see cref="HumanHealthController"/> has checked the mind.</summary>
        public static void PlayHitFlash(float viewKick)
        {
            SubSystems.GetOrNull<ScreenEffectsSubSystem>()?.TriggerHitFlash();
            // The victim's own view kicks with the flinch (combat.md §5).
            if (SceneRegistry<CameraFollow>.Count > 0)
            {
                SceneRegistry<CameraFollow>.All[0].AddImpulse(viewKick, HealthConstants.ViewKickSeconds);
            }
        }

        public static bool IsLocalOwnerMind(Entity entity)
        {
            return entity != null && entity.Mind != null
                && entity.Mind != Mind.Empty && entity.Mind.IsOwner;
        }
    }
}
