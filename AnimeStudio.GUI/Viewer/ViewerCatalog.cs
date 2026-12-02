#nullable enable
using System.Text.RegularExpressions;

namespace AnimeStudio.GUI.Viewer
{
    internal enum ViewerKind
    {
        Character,
        Building,
        Prop,
        Effect,
        Weapon,
        Environment,
        Camera,
        Other,
    }

    /// <summary>
    /// Recognises what an Endfield model is from its container path, its name and whether it is a rigged character
    /// (an Animator with an Avatar). Container folders win; names follow the art conventions (P_wpn_, P_prop_, fx, chr_ ...).
    /// </summary>
    internal static class ViewerCatalog
    {
        private static readonly (Regex Pattern, ViewerKind Kind)[] ContainerRules =
        {
            (new(@"/(characters?|chr|avatars?|npcs?|monsters?|enemies|enemy|mobs?)/", RegexOptions.IgnoreCase), ViewerKind.Character),
            (new(@"/(effects?|fx|vfx|particles?)/", RegexOptions.IgnoreCase), ViewerKind.Effect),
            (new(@"/(weapons?|wpn)/", RegexOptions.IgnoreCase), ViewerKind.Weapon),
            (new(@"/(buildings?|factory|factories|facility|facilities|structures?)/", RegexOptions.IgnoreCase), ViewerKind.Building),
            (new(@"/(props?|interactives?)/", RegexOptions.IgnoreCase), ViewerKind.Prop),
            (new(@"/(scenes?|maps?|levels?|terrain|environment|env)/", RegexOptions.IgnoreCase), ViewerKind.Environment),
        };

        private static readonly (Regex Pattern, ViewerKind Kind)[] NameRules =
        {
            (new(@"^(P_)?(wpn|weapon)[_ ]|_wpn_|sword|lance|spear|gun|武器", RegexOptions.IgnoreCase), ViewerKind.Weapon),
            (new(@"^(P_)?(fx|vfx|eff|effect)[_ ]|_fx[_ ]|fxmap|_effect\b|effect\b|beam geometry|particle", RegexOptions.IgnoreCase), ViewerKind.Effect),
            (new(@"^(cam\d|camera|position\b)", RegexOptions.IgnoreCase), ViewerKind.Camera),
            (new(@"^(P_)?(bld|building|fac|factory|struct|facility|house|tower)[_ ]|_bld_|_fac_|factory", RegexOptions.IgnoreCase), ViewerKind.Building),
            (new(@"^(chr|npc|mob|mon|enemy|boss|avatar|actor)[_ ]|^(SK_)?(chr|npc)|endmin|edmin|^actor$", RegexOptions.IgnoreCase), ViewerKind.Character),
            (new(@"^P_(prop|igroup|anm|inter|item|deco)|^dyn_|^prop[_ ]", RegexOptions.IgnoreCase), ViewerKind.Prop),
            (new(@"^P_|map\d|_lv\d|terrain|rock|tree|grass|cliff", RegexOptions.IgnoreCase), ViewerKind.Environment),
        };

        public static ViewerKind Classify(string name, string? container, bool rigged)
        {
            if (!string.IsNullOrEmpty(container))
                foreach (var (pattern, kind) in ContainerRules)
                    if (pattern.IsMatch("/" + container.Replace('\\', '/') + "/"))
                        return kind;
            foreach (var (pattern, kind) in NameRules)
                if (pattern.IsMatch(name))
                    return kind;
            return rigged ? ViewerKind.Character : ViewerKind.Other;
        }

        /// <summary>True when a clip name contains the character key as a whole word (wulfa matches A_actor_wulfa_run, not wulfas).</summary>
        public static bool NamesCharacter(string clip, string key) =>
            Regex.IsMatch(clip, $@"(?<![a-z0-9]){Regex.Escape(key)}(?![a-z])", RegexOptions.IgnoreCase);

        /// <summary>
        /// The token that names a character in its animation clips: the model name without its type prefix and number
        /// (chr_0003_endminf → endminf; npc_lady_hsteacher_a_29 → lady_hsteacher_a).
        /// </summary>
        public static string? CharacterKey(string name)
        {
            var key = Regex.Replace(name, @"^(SK_|P_)?(chr|npc|mob|mon|enemy|boss|actor|avatar)[_ ]?", "", RegexOptions.IgnoreCase);
            key = Regex.Replace(key, @"^\d+[_ ]", "");
            key = Regex.Replace(key, @"([_ ]\d+|\s*\(\d+\))+$", "");
            // Variant suffixes: chr_0028_wulfa_uimodel, _postmodel, _deco_1, _lod0 ...
            key = Regex.Replace(key, @"([_ ](ui|post|battle|show|lobby|story)?model|[_ ](mesh|lod\d|skin|body|deco|rig))+([_ ]\d+)?$", "", RegexOptions.IgnoreCase);
            return key.Length >= 3 ? key : null;
        }
    }
}
