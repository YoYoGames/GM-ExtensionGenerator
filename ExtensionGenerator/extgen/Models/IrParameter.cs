using codegencore.Models;

namespace extgen.Models
{
    /// <summary>
    /// Represents a function parameter in the intermediate representation.
    /// </summary>
    /// <param name="GmlDefault">
    /// For an optional parameter: a GML expression the generated wrapper assigns when the argument is undefined,
    /// before it's encoded (the <c>gml_default</c> attribute). It can use the wrapper's parameter names, which are the
    /// spec names with a leading underscore. Defaults are applied in parameter order, so an earlier parameter's
    /// default is already applied when a later one is computed. The spec's backtick value can't contain spaces. Null when the native
    /// side's own default applies.
    /// </param>
    /// <param name="FilePath">
    /// For a string parameter that's a path on disk (the <c>file_path</c> attribute): whether the native side reads
    /// the file or folder, or writes the file. A generator resolves a relative path the way GameMaker's own file
    /// functions do before passing it on. Null for any other parameter.
    /// </param>
    /// <remarks>
    /// GmlDefault is GameMaker-only: only the GML wrapper emitter honours it, and a generator that doesn't call through
    /// the GML wrapper must not accept it. It needs <c>gamemaker.wrappers.allowGmlAttributes</c>. FilePath is a meaning,
    /// not GML, so each generator implements it its own way, or rejects it. See
    /// <see cref="extgen.Planning.GmlAttributeValidator"/>.
    /// </remarks>
    public sealed record IrParameter(string Name, IrType Type, bool IsOptional, string? GmlDefault = null, IrFilePath? FilePath = null)
    {
        /// <summary>
        /// Creates a "self" parameter with the specified type.
        /// </summary>
        /// <param name="Type">The type of the self parameter.</param>
        /// <returns>A new IrParameter representing a self parameter.</returns>
        public static IrParameter Self(IrType Type) => new("self", Type, false);

        /// <summary>
        /// Whether a caller can leave out the parameter at <paramref name="index"/>, for the <c>[name]</c> form in doc
        /// comments. An optional (nullable) one can be. So can an untyped one after an optional one: it takes
        /// <c>undefined</c> as a value, and GML can only leave out the arguments at the end of a call, so leaving out the
        /// optional one leaves it out too. An untyped one on its own is still documented as required.
        /// </summary>
        public static bool CanOmit(IReadOnlyList<IrParameter> parameters, int index) =>
            parameters[index].Type is IrType.Nullable
            || (parameters[index].Type is IrType.Builtin { Kind: BuiltinKind.Any }
                && parameters.Take(index).Any(p => p.Type is IrType.Nullable));
    }

    /// <summary>What the native side does with a <c>file_path</c> parameter.</summary>
    public enum IrFilePath
    {
        /// <summary>Reads a file or folder: a relative path is looked for in the save area, then the bundle.</summary>
        Read,
        /// <summary>Writes a file: a relative path goes in the save area.</summary>
        Write,
    }
}
