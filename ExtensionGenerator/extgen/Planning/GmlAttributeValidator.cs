using codegencore.Models;
using extgen.Models;

namespace extgen.Planning
{
    /// <summary>
    /// Checks the GMIDL attributes that put hand-written GML into the generated wrapper: gml_default and gml_transform.
    /// They're GameMaker-specific. They work only because every call goes through the GML wrapper, and nothing checks
    /// the GML they add. So they're opt-in, they're limited to the targets where the wrapper is known to be the only
    /// way in, and gml_transform is limited to string parameters.
    /// </summary>
    public static class GmlAttributeValidator
    {
        /// <summary>The config setting that turns the attributes on, as it's written in config.json.</summary>
        public const string OptInSetting = "gamemaker.wrappers.allowGmlAttributes";

        /// <summary>Returns the problems found, or an empty list when the attributes are used only where allowed.</summary>
        public static List<string> Validate(IrCompilation compilation, ResolvedConfig rc)
        {
            var errors = new List<string>();
            var uses = compilation.GetAllFunctions((_, fn) => fn)
                .SelectMany(fn => fn.Parameters.Select(p => (fn, p)))
                .Where(x => x.p.GmlDefault is not null || x.p.GmlTransform is not null)
                .ToList();
            if (uses.Count == 0)
                return errors;

            static string Where((IrFunction fn, IrParameter p) x) =>
                $"'{x.p.Name}' of {x.fn.Name} ({(x.p.GmlTransform is not null ? "gml_transform" : "gml_default")})";

            var wrappers = rc.Raw.GameMaker.Wrappers;
            if (wrappers is not { Enabled: true, AllowGmlAttributes: true })
                errors.Add($"{Where(uses[0])}: gml_default and gml_transform add hand-written GML to the generated " +
                           $"wrapper, so they need {OptInSetting} set to true in the config" +
                           (uses.Count > 1 ? $" ({uses.Count} parameters use them)" : ""));

            // Android, iOS and tvOS have their own generators, which haven't been checked to see whether every call
            // still goes through the GML wrapper
            var mobile = new[] { (rc.AndroidEnabled, "android"), (rc.IosEnabled, "ios"), (rc.TvosEnabled, "tvos") }
                .Where(t => t.Item1).Select(t => t.Item2).ToList();
            if (mobile.Count > 0)
                errors.Add($"{Where(uses[0])}: gml_default and gml_transform aren't supported with the " +
                           $"{string.Join(", ", mobile)} target(s)");

            foreach (var x in uses.Where(x => x.p.GmlTransform is not null && !IsString(x.p.Type)))
                errors.Add($"{Where(x)}: gml_transform is only allowed on a string parameter");

            return errors;
        }

        private static bool IsString(IrType t) =>
            t is IrType.Builtin { Kind: BuiltinKind.String } ||
            t is IrType.Nullable { Underlying: IrType.Builtin { Kind: BuiltinKind.String } };
    }
}
