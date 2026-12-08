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
    /// <param name="GmlTransform">
    /// The name of a GML function the generated wrapper passes this argument through, after any gml_default and before
    /// it's encoded (the <c>gml_transform</c> attribute): <c>arg = fn(arg)</c>. It must return a value of the parameter's
    /// type, and must accept <c>undefined</c> for an optional parameter. For hand-written GML that adjusts an argument,
    /// such as resolving a relative file path. Null when there's none.
    /// </param>
    public sealed record IrParameter(string Name, IrType Type, bool IsOptional, string? GmlDefault = null, string? GmlTransform = null)
    {
        /// <summary>
        /// Creates a "self" parameter with the specified type.
        /// </summary>
        /// <param name="Type">The type of the self parameter.</param>
        /// <returns>A new IrParameter representing a self parameter.</returns>
        public static IrParameter Self(IrType Type) => new("self", Type, false);
    }

}
