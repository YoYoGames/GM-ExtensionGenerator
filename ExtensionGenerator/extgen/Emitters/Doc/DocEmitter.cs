using codegencore.Models;
using codegencore.Writers;
using codegencore.Writers.Concrete;
using extgen.Models;
using extgen.Models.Config;
using System.Collections.Immutable;
using System.Text;

namespace extgen.Emitters.Doc
{
    /// <summary>
    /// Emits JSDoc-style documentation for GameMaker extensions.
    /// </summary>
    internal sealed class DocEmitter(DocEmitterSettings settings, RuntimeNaming runtime) : IIrEmitter
    {
        /// <summary>
        /// Emits the documentation for the given compilation.
        /// </summary>
        public void Emit(IrCompilation comp, string outputDir)
        {
            var ext = comp.Name;
            var layout = new DocLayout(outputDir, settings);

            if (settings.Overwrite || !File.Exists(layout.FullPath))
            {
                WriteFileDoc(layout.OutputDir, $"{string.Format(layout.OutputFile, ext)}", w => EmitAll(w, comp));
            }
        }

        private static void WriteFileDoc(string dir, string name, Action<DocWriter> emit)
        {
            Directory.CreateDirectory(dir);
            using var tw = new StreamWriter(Path.Combine(dir, name), false, new UTF8Encoding(false));
            var text = new TextCodeWriter(tw, "    ");
            var doc = new DocWriter(text);
            emit(doc);
        }

        private void EmitAll(DocWriter w, IrCompilation c)
        {
            EmitFunctions(w, c);
            EmitStructs(w, c.Structs);
            EmitEnums(w, c.Enums);
            EmitConstants(w, c.Name, c.Constants);
        }

        private static void EmitFunctions(DocWriter w, IrCompilation c)
        {
            var allFunctions = c.GetAllFunctions(PatchStructMethod);

            foreach (var f in allFunctions)
            {
                w.JsDoc(spec =>
                {
                    spec.Tag("function_partial", f.Name);

                    foreach (var (p, i) in f.Parameters.Select((p, i) => (p, i)))
                    {
                        spec.Param(new(
                            p.Name,
                            JsDocType(p.Type),
                            Description: null,
                            Optional: IrParameter.CanOmit(f.Parameters, i)));
                    }

                    if (!IsVoid(f.ReturnType))
                        spec.Returns(JsDocType(f.ReturnType));

                    spec.Tag("function_end");
                });

                w.Line();
            }
        }

        private static IrFunction PatchStructMethod(IrStruct s, IrFunction f)
        {
            return f with { Name = $"{s.Name}::{f.Name}" };
        }

        private static void EmitStructs(DocWriter w, IImmutableList<IrStruct> structs)
        {
            foreach (var s in structs)
            {
                w.JsDoc(spec =>
                {
                    spec.Tag("struct_partial", s.Name);

                    foreach (var f in s.Fields)
                    {
                        spec.Member(new(
                            f.Name,
                            JsDocType(f.Type),
                            Description: null,
                            Optional: IsNullable(f.Type)));
                    }

                    spec.Tag("struct_end");
                });

                w.Line();
            }
        }

        private static void EmitEnums(DocWriter w, IImmutableList<IrEnum> enums)
        {
            foreach (var e in enums)
            {
                w.JsDoc(spec =>
                {
                    spec.Tag("enum_partial", e.Name);

                    foreach (var m in e.Members)
                    {
                        spec.Member(new(
                            m.Name,
                            null,
                            Description: null,
                            Optional: false));
                    }

                    spec.Tag("enum_end");
                });

                w.Line();
            }
        }

        private void EmitConstants(DocWriter w, string ext, ImmutableArray<IrConstant> constants)
        {
            // No constants, no partial: the struct and enum emitters already emit nothing for an
            // empty collection, and an empty named partial is what collides across extensions.
            if (constants.IsDefaultOrEmpty)
                return;

            w.JsDoc(spec =>
            {
                spec.Tag("const_partial", string.Format(settings.MacrosGroup, ext));

                foreach (var c in constants)
                {
                    spec.Member(new(
                        c.Name,
                        null,
                        Description: $"(value: '{c.Literal}')",
                        Optional: false));
                }

                spec.Tag("const_end");
            });

            w.Line();
        }

        private static bool IsVoid(IrType t) =>
            t is IrType.Builtin { Kind: BuiltinKind.Void };

        private static bool IsNullable(IrType t) =>
            t is IrType.Nullable;

        private static IrType StripNullable(IrType t) =>
            t is IrType.Nullable n ? n.Underlying : t;

        public static string JsDocType(IrType t)
        {
            // Nullable affects "optional" flag; for the type string the underlying type is described.
            t = StripNullable(t);

            if (t is IrType.Array a)
            {
                // A fixed length isn't written into the type: gm-ext updateDocs rejects any text after the closing
                // bracket (for example "Array[Real]/*len:10*/"), so the docs couldn't be built
                return $"Array[{JsDocType(a.Element)}]";
            }

            if (t is IrType.Named named)
            {
                return named.Kind switch
                {
                    NamedKind.Struct => $"Struct.{named.Name}",
                    NamedKind.Enum => $"Enum.{named.Name}",
                    _ => named.Name
                };
            }

            if (t is IrType.Builtin b)
            {
                return b.Kind switch
                {
                    BuiltinKind.Bool => "Bool",

                    BuiltinKind.Int8 or BuiltinKind.UInt8
                    or BuiltinKind.Int16 or BuiltinKind.UInt16
                    or BuiltinKind.Int32 or BuiltinKind.UInt32
                    or BuiltinKind.Int64 or BuiltinKind.UInt64
                    or BuiltinKind.Float32 or BuiltinKind.Float64
                        => "Real",

                    BuiltinKind.String => "String",

                    BuiltinKind.Any => "Any",
                    BuiltinKind.AnyArray => "Array",
                    BuiltinKind.AnyMap => "Struct",

                    BuiltinKind.Function => "Function",
                    BuiltinKind.Buffer => "Buffer",

                    BuiltinKind.Pointer => "Pointer",

                    BuiltinKind.Void => "Undefined",

                    _ => "Any"
                };
            }

            return "Any";
        }
    }
}
