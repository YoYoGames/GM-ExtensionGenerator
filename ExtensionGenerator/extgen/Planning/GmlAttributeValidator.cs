using codegencore.Models;
using extgen.Models;

namespace extgen.Planning
{
    /// <summary>
    /// Checks the GMIDL parameter attributes that only the GML wrapper emitter supports:
    /// <list type="bullet">
    /// <item>gml_default puts hand-written GML into the generated wrapper. It's GameMaker-only and nothing checks the
    /// GML, so it's opt-in (gamemaker.wrappers.allowGmlAttributes).</item>
    /// <item>file_path says a string parameter is a path to read or write. It's a meaning rather than code, but so far
    /// only the GML wrapper implements it.</item>
    /// </list>
    /// Both are rejected when a target's generator hasn't been checked to see whether every call goes through the GML
    /// wrapper (Android, iOS and tvOS).
    /// </summary>
    public static class GmlAttributeValidator
    {
        /// <summary>The config setting that turns gml_default on, as it's written in config.json.</summary>
        public const string OptInSetting = "gamemaker.wrappers.allowGmlAttributes";

        /// <summary>Returns the problems found, or an empty list when the attributes are used only where allowed.</summary>
        public static List<string> Validate(IrCompilation compilation, ResolvedConfig rc)
        {
            var errors = new List<string>();
            var parameters = compilation.GetAllFunctions((_, fn) => fn)
                .SelectMany(fn => fn.Parameters.Select(p => (fn, p)))
                .ToList();
            var defaults = parameters.Where(x => x.p.GmlDefault is not null).ToList();
            var paths = parameters.Where(x => x.p.FilePath is not null).ToList();

            static string Where((IrFunction fn, IrParameter p) x, string attribute) =>
                $"'{x.p.Name}' of {x.fn.Name} ({attribute})";

            var wrappers = rc.Raw.GameMaker.Wrappers;
            var wrappersEnabled = wrappers is { Enabled: true };
            if (defaults.Count > 0 && !wrappersEnabled)
                errors.Add($"{Where(defaults[0], "gml_default")}: gml_default is applied in the GML wrapper, so it " +
                           "needs the wrapper generated (gamemaker.wrappers enabled)");
            else if (defaults.Count > 0 && wrappers is not { AllowGmlAttributes: true })
                errors.Add($"{Where(defaults[0], "gml_default")}: gml_default adds hand-written GML to the generated " +
                           $"wrapper, so it needs {OptInSetting} set to true in the config" +
                           (defaults.Count > 1 ? $" ({defaults.Count} parameters use it)" : ""));

            if (paths.Count > 0 && !wrappersEnabled)
                errors.Add($"{Where(paths[0], "file_path")}: file_path is resolved in the GML wrapper, so it needs " +
                           "the wrapper generated (gamemaker.wrappers enabled)");

            // Android, iOS and tvOS have their own generators, which haven't been checked to see whether every call
            // still goes through the GML wrapper
            var mobile = new[] { (rc.AndroidEnabled, "android"), (rc.IosEnabled, "ios"), (rc.TvosEnabled, "tvos") }
                .Where(t => t.Item1).Select(t => t.Item2).ToList();
            if (mobile.Count > 0)
            {
                if (defaults.Count > 0)
                    errors.Add($"{Where(defaults[0], "gml_default")}: gml_default isn't supported with the " +
                               $"{string.Join(", ", mobile)} target(s)");
                if (paths.Count > 0)
                    errors.Add($"{Where(paths[0], "file_path")}: file_path isn't supported with the " +
                               $"{string.Join(", ", mobile)} target(s) yet");
            }

            return errors;
        }
    }
}
