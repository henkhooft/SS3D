using System.Collections.Generic;
using SS3D.Logging;
using SS3D.Systems.Entities.Character;

namespace SS3D.Systems.Entities
{
    /// <summary>
    /// Server-only: the latest lobby character each ckey sent, kept for this server session and applied at that
    /// player's next spawn. <see cref="EntitySubSystem"/> owns one and delegates its received characters to it.
    /// </summary>
    internal sealed class CharacterAppearanceStore
    {
        /// <summary>Server-only: latest lobby character per ckey.</summary>
        private readonly Dictionary<string, CharacterAppearance> _appearances = new();

        /// <summary>
        /// Keeps <paramref name="player"/>'s latest lobby character; applied at their next spawn, never to a body
        /// that already exists.
        /// </summary>
        /// <param name="player">The sender.</param>
        /// <param name="received">The character as the client sent it.</param>
        /// <param name="logContext">The sender of the log line when the name is refused.</param>
        public void Store(Player player, CharacterAppearance received, object logContext)
        {
            CharacterAppearance appearance = received.Sanitized();
            // The creator only saves valid names; anything else came from an old or modified client. The body keeps
            // the look and goes by the player's ckey (Mind.DisplayName).
            if (!CharacterNameRules.TryNormalize(appearance.Name, out string name, out CharacterNameError error))
            {
                Log.Warning(logContext, "Refused character name from {ckey}: {error}", Logs.ServerOnly, player.Ckey, error);
            }

            appearance.Name = name;
            _appearances[player.Ckey] = appearance;
        }

        /// <summary>
        /// Gives <paramref name="mind"/> the character name and <paramref name="entity"/> the look that
        /// <paramref name="player"/> last sent, if they sent one.
        /// </summary>
        public void ApplyTo(Player player, Mind mind, Entity entity)
        {
            if (_appearances.TryGetValue(player.Ckey, out CharacterAppearance appearance))
            {
                mind.CharacterName.Value = appearance.Name;
                if (entity is Human human)
                {
                    human.SetAppearance(appearance);
                }
            }
        }
    }
}
