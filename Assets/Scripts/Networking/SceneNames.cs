using System;

namespace WeBall.Networking
{
    /// <summary>
    /// Names of the scenes in the game flow: Connect -> each level in order.
    /// </summary>
    public static class SceneNames
    {
        public const string Connect = "Connect";

        /// <summary>Not part of the flow for now. It comes back when saving does.</summary>
        public const string Lobby = "Lobby";

        /// <summary>In play order. Each one also has to be in the Build Settings scene list.</summary>
        static readonly string[] Levels = { "Level 1" };

        public static string FirstLevel => Levels[0];

        /// <summary>The level after the given one, looping back to the first after the last.</summary>
        public static string LevelAfter(string level) => Levels[(Array.IndexOf(Levels, level) + 1) % Levels.Length];
    }
}
