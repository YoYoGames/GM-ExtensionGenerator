using codegencore.Models;
using codegencore.Writers.JSDoc;
using codegencore.Writers.Lang;
using extgen.Emitters.Doc;
using extgen.Extensions;
using extgen.Models;
using extgen.Models.Utils;
using extgen.Utils;
using extgencore.Helpers;
using System.Collections.Immutable;

namespace extgen.Emitters.Gml
{
    /// <summary>
    /// Generates GameMaker Language (GML) wrapper code and extension interface.
    /// </summary>
    public sealed class GmlEmitter(GmlEmitterSettings settings) : IIrEmitter
    {
        private const string InternalArgBuffer = "__args_buffer__";
        private const string InternalRetBuffer = "__ret_buffer__";
        private const string InternalDecodersArray = "__decoders__";

        private const string ExtCoreArgsBuffer = "__ext_core_get_args_buffer";
        private const string ExtCoreRetBuffer = "__ext_core_get_ret_buffer";
        private const string ExtCoreMarshalValue = "__ext_core_buffer_marshal_value";
        private const string ExtCoreUnmarshalValue = "__ext_core_buffer_unmarshal_value";
        private const string ExtCoreFunctionRegister = "__ext_core_function_register";
        private const string ExtCoreFunctionDispatcher = "__GMNativeFunctionDispatcher";

        /// <summary>
        /// Emits GML code for the given compilation unit.
        /// </summary>
        /// <param name="comp">The IR compilation containing functions, structs, and types to emit.</param>
        /// <param name="dir">The output directory for generated files.</param>
        public void Emit(IrCompilation comp, string dir)
        {
            var ctx = new GmlEmitterContext(comp.Name, settings);
            var layout = new GmlLayout(dir, settings);

            switch (settings.Mode) 
            {
                case GmlEmitterMode.Wrapper:
                    var enums = new IrTypeEnumResolver(comp.Enums);
                    FileEmitHelpers.WriteGml(layout.OutputFolder, $"{layout.OutputFile}.gml", w => EmitAll(ctx, comp, enums, w));
                    break;
                case GmlEmitterMode.Runtime:
                    var output = Path.Combine(layout.OutputFolder, $"{layout.OutputFile}.gml");
                    ResourceWriter.WriteTextResource(typeof(Program).Assembly, "extgen.Resources.Gml.ExtensionCore_api.gml", output);
                    break;
            }
        }

        private static void EmitAll(GmlEmitterContext ctx, IrCompilation c, IIrTypeEnumResolver enums, GmlWriter w)
        {
            w.Comment("##### extgen :: Auto-generated file do not edit!! #####").Line();

            EmitMacros(c.Constants, w);
            EmitEnums(c.Enums, w);
            EmitConstructors(ctx, c.Structs, enums, w);
            EmitCodecs(ctx, c.Structs, enums, w);
            EmitFunctions(ctx, c.Functions, enums, w);

            EmitHandlerRegistration(c, w);
            EmitExports(c, w);
        }

        private static void EmitFunctions(GmlEmitterContext ctx, ImmutableArray<IrFunction> funcs, IIrTypeEnumResolver enums, GmlWriter w)
        {
            w.Section("Functions").Line();
            foreach (var fn in funcs)
            {
                EmitWrapper(ctx, enums, fn, w);
                w.Line();
            }
        }

        private static void EmitCodecs(GmlEmitterContext ctx, ImmutableArray<IrStruct> structs, IIrTypeEnumResolver enums, GmlWriter w)
        {
            w.Section("Codecs").Line();
            foreach (var s in structs)
            {
                EmitEncoder(ctx, enums, s, w);
                w.Line();
                EmitDecoder(ctx, enums, s, w);
                w.Line();
            }
        }

        private static void EmitConstructors(GmlEmitterContext ctx, ImmutableArray<IrStruct> structs, IIrTypeEnumResolver enums, GmlWriter w)
        {
            w.Section("Constructors").Line();
            foreach (var s in structs)
            {
                EmitStruct(ctx, enums, s, w);
                w.Line();
            }
        }

        private static void EmitEnums(ImmutableArray<IrEnum> enums, GmlWriter w)
        {
            w.Section("Enums").Line();
            foreach (var e in enums)
            {
                EmitEnum(e, w);
                w.Line();
            }
        }

        private static void EmitMacros(ImmutableArray<IrConstant> constants, GmlWriter w)
        {
            w.Section("Macros").Line();
            foreach (var cst in constants)
            {
                EmitConstant(cst, w);
                w.Line();
            }
        }

        private static void EmitHandlerRegistration(IrCompilation c, GmlWriter w)
        {
            // decoder registry
            w.Line("/// @ignore");
            w.Function($"__{c.Name}_get_decoders", [], funcBody =>
            {
                funcBody.Assign(InternalDecodersArray,
                    expr => expr.ArrayLiteral(c.Structs.Select(s => $"__{s.Name}_decode"), true),
                    VariableScope.Static);
                funcBody.Return(InternalDecodersArray);
            });

            // dispatcher (only if any param uses Function)
            var usesFunctions = c.Functions.Any(f => f.Parameters.Any(p => p.Type.ContainsBuiltin(BuiltinKind.Function)));
            if (usesFunctions)
            {
                w.Line("/// @ignore");
                w.Function($"__{c.Name}_get_dispatcher", [], funcBody =>
                {
                    funcBody.Assign("__dispatcher__",
                        $"new {ExtCoreFunctionDispatcher}(__{c.Name}_invocation_handler, __{c.Name}_get_decoders())",
                        VariableScope.Static);
                    funcBody.Return("__dispatcher__");
                });
            }

            if (c.HasFilePathParameter())
                EmitFilePathResolvers(c.Name, w);

            w.Line("/// @ignore");
            w.Function($"__{c.Name}_is_available", [], funcBody =>
            {
                funcBody.Assign("__available__", $"extension_exists(\"{c.Name}\")", VariableScope.Static);
                funcBody.Return("__available__");
            });
        }

        private static string FilePathResolver(string extName, IrFilePath kind) =>
            kind == IrFilePath.Read ? $"__{extName}_resolve_read_path" : $"__{extName}_resolve_write_path";

        /// <summary>
        /// Emits the functions that resolve <c>file_path</c> arguments. A relative path is resolved the way GameMaker's
        /// file functions do it: a file to read is looked for in the save area, then in the bundle (the included files),
        /// and a file to write goes in the save area. An absolute path, a relative path to read that's in neither place,
        /// and anything that isn't a non-empty string are passed on unchanged.
        /// </summary>
        private static void EmitFilePathResolvers(string extName, GmlWriter w)
        {
            w.Line("/// @ignore");
            w.Line($"function __{extName}_path_is_absolute(_path)");
            w.Line("{");
            w.Line("    if (string_length(_path) == 0) return false;");
            w.Line("    var _first = string_char_at(_path, 1);");
            w.Line("    if (_first == \"/\" || _first == \"\\\\\") return true;");
            w.Line("    // A Windows drive, such as \"C:\\\" or \"C:/\". Only on Windows: elsewhere \"a:b\" is a relative name");
            w.Line("    return os_type == os_windows && string_length(_path) >= 2 && string_char_at(_path, 2) == \":\";");
            w.Line("}");
            w.Line();
            w.Line("/// @ignore");
            w.Line($"function {FilePathResolver(extName, IrFilePath.Read)}(_path)");
            w.Line("{");
            w.Line($"    if (!is_string(_path) || _path == \"\" || __{extName}_path_is_absolute(_path)) return _path;");
            w.Line("    // The runner's own lookup, where it gives extensions one; it finds files, not folders");
            w.Line($"    var _native = __{extName}_resolve_path(_path, 0);");
            w.Line("    if (_native != \"\") return _native;");
            w.Line("    var _save = game_save_id + _path;");
            w.Line("    if (file_exists(_save) || directory_exists(_save)) return _save;");
            w.Line("    var _bundle = working_directory + _path;");
            w.Line("    if (file_exists(_bundle) || directory_exists(_bundle)) return _bundle;");
            w.Line("    return _path;");
            w.Line("}");
            w.Line();
            w.Line("/// @ignore");
            w.Line($"function {FilePathResolver(extName, IrFilePath.Write)}(_path)");
            w.Line("{");
            w.Line($"    if (!is_string(_path) || _path == \"\" || __{extName}_path_is_absolute(_path)) return _path;");
            w.Line($"    var _native = __{extName}_resolve_path(_path, 1);");
            w.Line("    if (_native != \"\") return _native;");
            w.Line("    return game_save_id + _path;");
            w.Line("}");
        }

        /// <summary>
        /// Emits the <c>#export</c> directive naming this file's public surface.
        /// </summary>
        /// <remarks>
        /// A prefab's symbols are private to the prefab unless exported, so without this line a
        /// project that installs the extension as a prefab cannot see a single generated name.
        /// The compiler promotes exactly three kinds of symbol across that boundary - macros,
        /// enums and script functions - and warns about anything else it is handed. Native
        /// extension functions are therefore left out on purpose: they resolve through the merged
        /// extension table rather than the export list, so naming one here would only produce an
        /// "unable to find symbol" warning.
        /// </remarks>
        private static void EmitExports(IrCompilation c, GmlWriter w)
        {
            // Same order the declarations appear in above, so the line reads as a summary of the file.
            IEnumerable<string> exported =
            [
                .. c.Constants.Select(cst => cst.Name),
                .. c.Enums.Select(e => e.Name),
                .. c.Structs.Where(s => !s.Hidden).Select(s => s.Name),
                .. c.Functions.Where(fn => !fn.Hidden && HasWrapper(fn)).Select(fn => fn.Name),
            ];

            var names = exported.Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0)
                return;

            w.Section("Exports").Line();

            // #export is parsed to the end of the line, so the list is never wrapped.
            w.Line($"#export {string.Join(", ", names)}");
        }

        /// <summary>
        /// Whether a function gets a GML wrapper. One that needs neither buffer is called straight
        /// through as an extension function, so there is no script for the export list to name.
        /// </summary>
        private static bool HasWrapper(IrFunction fn)
            => IrAnalysis.NeedsArgsBuffer(fn) || IrAnalysis.NeedsRetBuffer(fn);

        private static void EmitConstant(IrConstant cst, GmlWriter w)
            => w.Line($"#macro {cst.Name} {cst.Literal}");

        private static void EmitEnum(IrEnum e, GmlWriter w)
            => w.Enum(e.Name, e.Members.Select(m => new EnumMember(m.Name, m.DefaultLiteral)));

        private static void EmitStruct(GmlEmitterContext ctx, IIrTypeEnumResolver enums, IrStruct s, GmlWriter w)
        {
            w.JsDoc(builder =>
            {
                builder.Returns(JsDocType(new IrType.Named(NamedKind.Struct, s.Name)));

                if (s.Hidden)
                    builder.Tag("ignore");
            });
            w.Struct(s.Name, body =>
            {

                w.JsDoc(builder =>
                {
                    builder.Summary("Internally generated hash for quick validation");
                    builder.Tag("ignore");
                });
                body.Assign("__uid", StringHash.ToUInt32(s.Name).ToString(), VariableScope.Static).Line();

                foreach (var f in s.Fields)
                    body.Assign($"self.{f.Name}", f.Value ?? "undefined");

                body.Line();
                foreach (var fn in s.Functions)
                {
                    var patchedFunc = fn with { Parameters = [.. fn.Parameters.Select(p => p with { Name = $"_{p.Name}" })] };
                    body.JsDoc(builder =>
                    {
                        foreach (var (p, i) in patchedFunc.Parameters.Select((p, i) => (p, i)))
                            builder.Param(new ParamDoc(p.Name, JsDocType(p.Type), Optional: IrParameter.CanOmit(patchedFunc.Parameters, i)));

                        if (!patchedFunc.ReturnType.IsVoid())
                            builder.Returns(JsDocType(fn.ReturnType));

                        if (fn.Hidden)
                            builder.Tag("ignore");
                    });

                    body.Assign(fn.Name, fnExp => fnExp.Method(patchedFunc.Parameters.Select(p => p.Name), fnBody =>
                    {
                        patchedFunc = IrFunctionUtil.PatchStructMethod(s, patchedFunc);
                        EmitWrapperBody(ctx, enums, patchedFunc, fnBody);
                    }), VariableScope.Static);
                }
            });
        }

        private static void EmitEncoder(GmlEmitterContext ctx, IIrTypeEnumResolver enums, IrStruct s, GmlWriter w)
        {
            const string bufferName = "_buffer";

            w.JsDoc(builder =>
            {
                builder.Line($"@func __{s.Name}_encode(_inst, {bufferName}, _offset, _where)");
                builder.Param(new ParamDoc("_inst", $"Struct.{s.Name}"));
                builder.Param(new ParamDoc(bufferName, "Id.Buffer"));
                builder.Param(new ParamDoc("_offset", "Real"));
                builder.Param(new ParamDoc("_where", "String"));
                builder.Tag("ignore");
            });

            w.Function($"__{s.Name}_encode", ["_inst", bufferName, "_offset", "_where = _GMFUNCTION_"], fn =>
            {
                fn.Call("buffer_seek", bufferName, "buffer_seek_start", "_offset").Line(";");

                fn.With("_inst", withBody =>
                {
                    foreach (var f in s.Fields)
                    {
                        fn.Comment($"field: {f.Name}, type: {f.Type.ToDebugString()}");
                        WriteValue(ctx, enums, fn, $"self.{f.Name}", f.Type, bufferName, "_where");
                        fn.Line();
                    }
                });
            });
        }

        private static void EmitDecoder(GmlEmitterContext ctx, IIrTypeEnumResolver enums, IrStruct s, GmlWriter w)
        {
            const string bufferName = "_buffer";

            var usesDynamic = s.Fields.Any(p =>
                p.Type.ContainsBuiltin(BuiltinKind.Any) ||
                p.Type.ContainsBuiltin(BuiltinKind.AnyArray) ||
                p.Type.ContainsBuiltin(BuiltinKind.AnyMap));

            w.JsDoc(builder =>
            {
                builder.Line($"@func __{s.Name}_decode({bufferName}, _offset)");
                builder.Param(new ParamDoc(bufferName, "Id.Buffer"));
                builder.Param(new ParamDoc("_offset", "Real"));
                builder.Returns($"Struct.{s.Name}");
                builder.Tag("ignore");
            });

            w.Function($"__{s.Name}_decode", [bufferName, "_offset"], fn =>
            {
                if (usesDynamic)
                    fn.Assign(InternalDecodersArray, $"__{ctx.ExtName}_get_decoders()", VariableScope.Local).Line();

                fn.Call("buffer_seek", bufferName, "buffer_seek_start", "_offset").Line(";");

                fn.Line();
                fn.Assign("_inst", $"new {s.Name}()", VariableScope.Local);

                fn.With("_inst", withBody =>
                {
                    foreach (var f in s.Fields)
                    {
                        fn.Comment($"field: {f.Name}, type: {f.Type.ToDebugString()}");
                        ReadValue(enums, fn, $"self.{f.Name}", f.Type, bufferName);
                        fn.Line();
                    }
                });

                fn.Line();
                fn.Return("_inst");
            });
        }

        private static void EmitWrapper(GmlEmitterContext ctx, IIrTypeEnumResolver enums, IrFunction fn, GmlWriter w)
        {
            if (!HasWrapper(fn))
            {
                w.Comment($"Skipping function {fn.Name} (no wrapper is required)").Line();
                return;
            }

            fn = fn with { Parameters = [.. fn.Parameters.Select(p => p with { Name = $"_{p.Name}" })] };
            w.JsDoc(builder =>
            {
                foreach (var (p, i) in fn.Parameters.Select((p, i) => (p, i)))
                    builder.Param(new ParamDoc(p.Name, JsDocType(p.Type), Optional: IrParameter.CanOmit(fn.Parameters, i)));

                if (!fn.ReturnType.IsVoid())
                    builder.Returns(JsDocType(fn.ReturnType));

                if (fn.Hidden)
                    builder.Tag("ignore");
            });

            w.Function(fn.Name, fn.Parameters.Select(p => p.Name), body =>
            {
                EmitWrapperBody(ctx, enums, fn, body);
            });
        }

        private static void EmitWrapperBody(GmlEmitterContext ctx, IIrTypeEnumResolver enums, IrFunction fn, GmlWriter body) 
        {
            bool needArgsBuf = IrAnalysis.NeedsArgsBuffer(fn);
            bool needRetBuf = IrAnalysis.NeedsRetBuffer(fn);

            body.Assign("__available__", $"__{ctx.ExtName}_is_available()", VariableScope.Local);
            body.Line("if (!__available__) return;").Line();

            var usesFunctions = fn.Parameters.Any(p => p.Type.ContainsBuiltin(BuiltinKind.Function));
            if (usesFunctions)
                body.Assign("__dispatcher__", $"__{ctx.ExtName}_get_dispatcher()", VariableScope.Local).Line();

            // only the read path consumes the decoders — parameters are written, never decoded
            var usesDynamic = fn.ReturnType.ContainsBuiltin(BuiltinKind.Any) ||
                fn.ReturnType.ContainsBuiltin(BuiltinKind.AnyArray) ||
                fn.ReturnType.ContainsBuiltin(BuiltinKind.AnyMap);
            if (usesDynamic)
                body.Assign(InternalDecodersArray, $"__{ctx.ExtName}_get_decoders()", VariableScope.Local).Line();

            // gml_default: fill in an undefined optional argument before any argument is encoded. Defaults are applied in
            // parameter order, so a default can use the arguments before it (with their own defaults applied) and the
            // arguments after it as the caller passed them
            foreach (var p in fn.Parameters.Where(p => p.GmlDefault is not null))
                body.Line($"if (is_undefined({p.Name})) {p.Name} = {p.GmlDefault};");
            if (fn.Parameters.Any(p => p.GmlDefault is not null))
                body.Line();

            // file_path: resolve a relative path, after its default and before it's encoded
            foreach (var p in fn.Parameters.Where(p => p.FilePath is not null))
                body.Line($"{p.Name} = {FilePathResolver(ctx.ExtName, p.FilePath!.Value)}({p.Name});");
            if (fn.Parameters.Any(p => p.FilePath is not null))
                body.Line();

            if (needArgsBuf)
            {
                body.Assign(InternalArgBuffer, expr => expr.Call(ExtCoreArgsBuffer, []), VariableScope.Local).Line();
                foreach (var p in fn.Parameters)
                {
                    body.Comment($"param: {p.Name}, type: {p.Type.ToDebugString()}");
                    WriteValue(ctx, enums, body, p.Name, p.Type, InternalArgBuffer, "_GMFUNCTION_");
                    body.Line();
                }
            }

            if (needRetBuf)
                body.Assign(InternalRetBuffer, expr => expr.Call(ExtCoreRetBuffer, Array.Empty<string>()), VariableScope.Local).Line();

            List<string> args = [];
            if (needArgsBuf)
            {
                args.AddRange([$"buffer_get_address({InternalArgBuffer})", $"buffer_tell({InternalArgBuffer})"]);
            }
            else
            {
                // direct args are those passed without serialization
                foreach (var p in IrAnalysis.DirectArgs(fn)) args.Add(p.Name);
            }

            if (needRetBuf)
                args.AddRange([$"buffer_get_address({InternalRetBuffer})", $"buffer_get_size({InternalRetBuffer})"]);

            body.Assign("__return_value__", expr => expr.Call($"__{fn.Name}", [.. args]), VariableScope.Local).Line();

            if (needRetBuf)
            {
                body.Assign("__result__", "undefined", VariableScope.Local);
                ReadValue(enums, body, "__result__", fn.ReturnType, InternalRetBuffer);
                body.Line("return __result__;");
            }
            else if (fn.ReturnType is IrType.Builtin { Kind: BuiltinKind.Bool })
            {
                // A bool return rides the native double; bool() makes it a GML bool so the
                // value passes the is_bool gate of any wrapper it is fed back into.
                body.Line("return bool(__return_value__);");
            }
            else
            {
                body.Line("return __return_value__;");
            }
        }

        private static void WriteValue(GmlEmitterContext ctx, IIrTypeEnumResolver enums, GmlWriter w, string id, IrType t, string buf, string where)
        {
            // Nullable: presence bool + payload
            if (t is IrType.Nullable nn)
            {
                WriteOptional(ctx, enums, w, id, nn.Underlying, buf, where);
                return;
            }

            // Array: length (if dynamic) + elements
            if (t is IrType.Array arr)
            {
                w.Line(EmitCheck(id, t, where));

                if (arr.FixedLength is null)
                {
                    w.Assign("__length__", expr => expr.Call("array_length", id), VariableScope.Local);
                    w.Call("buffer_write", buf, "buffer_u32", "__length__").Line(";");
                }

                var lenExpr = arr.FixedLength.HasValue ? arr.FixedLength.Value.ToString() : "__length__";
                w.For("var _i = 0", $"_i < {lenExpr}", "++_i", forBody =>
                {
                    WriteValue(ctx, enums, forBody, $"{id}[_i]", arr.Element, buf, where);
                });
                return;
            }

            // Atomic
            w.Line(EmitCheck(id, t, where));

            switch (t)
            {
                case IrType.Builtin b:
                    WriteBuiltin(ctx, w, id, b.Kind, buf, where);
                    return;

                case IrType.Named { Kind: NamedKind.Struct, Name: var structName }:
                    w.Call($"__{structName}_encode", id, buf, $"buffer_tell({buf})", where).Line(";");
                    return;

                case IrType.Named { Kind: NamedKind.Enum, Name: var enumName }:
                    {
                        var underlying = enums.GetUnderlying(enumName);
                        w.Line(EmitCheck(id, underlying, where));
                        w.Call("buffer_write", buf, GmlBufCode(underlying), id).Line(";");
                        return;
                    }

                default:
                    throw new NotSupportedException($"GML emitter: write type ({t.ToDebugString()}) not supported.");
            }
        }

        private static void WriteBuiltin(GmlEmitterContext ctx, GmlWriter w, string id, BuiltinKind kind, string buf, string where)
        {
            switch (kind)
            {
                case BuiltinKind.String:
                    // write length + payload
                    w.Call("buffer_write", buf, "buffer_u32", $"string_byte_length({id})").Line(";");
                    w.Call("buffer_write", buf, GmlBufCode(new IrType.Builtin(BuiltinKind.String)), id).Line(";");
                    return;

                case BuiltinKind.Buffer:
                    w.Call($"__{ctx.ExtName}_queue_buffer", $"buffer_get_address({id})", $"buffer_get_size({id})").Line(";");
                    return;

                case BuiltinKind.Pointer:
                    w.Call("buffer_write", buf, "buffer_u64", $"int64({id})").Line(";");
                    return;

                case BuiltinKind.Function:
                    w.Assign($"{id}_handle", expr => expr.Call(ExtCoreFunctionRegister, id, "__dispatcher__"), VariableScope.Local);
                    w.Call("buffer_write", buf, "buffer_u64", $"{id}_handle").Line(";");
                    return;

                case BuiltinKind.Any:
                case BuiltinKind.AnyArray:
                case BuiltinKind.AnyMap:
                    w.Call(ExtCoreMarshalValue, buf, id).Line(";");
                    return;

                // numeric/bool
                case BuiltinKind.Bool:
                case BuiltinKind.Int8:
                case BuiltinKind.UInt8:
                case BuiltinKind.Int16:
                case BuiltinKind.UInt16:
                case BuiltinKind.Int32:
                case BuiltinKind.UInt32:
                case BuiltinKind.Int64:
                case BuiltinKind.UInt64:
                case BuiltinKind.Float32:
                case BuiltinKind.Float64:
                    w.Call("buffer_write", buf, GmlBufCode(new IrType.Builtin(kind)), id).Line(";");
                    return;

                case BuiltinKind.Void:
                    // nothing to write
                    return;

                default:
                    throw new NotSupportedException($"GML emitter: builtin write kind {kind} not supported.");
            }
        }

        private static void ReadValue(IIrTypeEnumResolver enums, GmlWriter w, string id, IrType t, string buf)
        {
            // Nullable: presence bool + payload
            if (t is IrType.Nullable nn)
            {
                ReadOptional(enums, w, id, nn.Underlying, buf);
                return;
            }

            // Array: length (if dynamic) + elements
            if (t is IrType.Array arr)
            {
                if (arr.FixedLength is null)
                    w.Assign("__length__", expr => expr.Call("buffer_read", buf, "buffer_u32"), VariableScope.Local);

                var lenExpr = arr.FixedLength.HasValue ? arr.FixedLength.Value.ToString() : "__length__";

                w.Assign(id, expr => expr.Call("array_create", lenExpr));
                w.For("var _i = 0", $"_i < {lenExpr}", "++_i", forBody =>
                {
                    ReadValue(enums, forBody, $"{id}[_i]", arr.Element, buf);
                });
                return;
            }

            // Atomic
            switch (t)
            {
                case IrType.Builtin b:
                    ReadBuiltin(w, id, b.Kind, buf);
                    return;

                case IrType.Named { Kind: NamedKind.Enum, Name: var enumName }:
                    {
                        var underlying = enums.GetUnderlying(enumName);
                        w.Assign(id, expr => expr.Call("buffer_read", buf, GmlBufCode(underlying)));
                        return;
                    }

                case IrType.Named { Kind: NamedKind.Struct, Name: var structName }:
                    w.Assign(id, expr => expr.Call($"__{structName}_decode", buf, $"buffer_tell({buf})"));
                    return;

                default:
                    throw new NotSupportedException($"GML emitter: read type ({t.ToDebugString()}) not supported.");
            }
        }

        private static void ReadBuiltin(GmlWriter w, string id, BuiltinKind kind, string buf)
        {
            // string layout: skip length then read string
            if (kind == BuiltinKind.String)
                w.Call("buffer_read", buf, "buffer_u32").Line(";");

            switch (kind)
            {
                case BuiltinKind.Any:
                case BuiltinKind.AnyArray:
                case BuiltinKind.AnyMap:
                    w.Assign(id, expr => expr.Call(ExtCoreUnmarshalValue, buf, InternalDecodersArray));
                    return;

                // buffer_read(buffer_bool) answers an int32, not a GML bool; bool() makes
                // struct fields, returns and array elements pass the is_bool gate.
                case BuiltinKind.Bool:
                    w.Assign(id, expr => expr.Call("bool", $"buffer_read({buf}, buffer_bool)"));
                    return;

                case BuiltinKind.Int8:
                case BuiltinKind.UInt8:
                case BuiltinKind.Int16:
                case BuiltinKind.UInt16:
                case BuiltinKind.Int32:
                case BuiltinKind.UInt32:
                case BuiltinKind.Int64:
                case BuiltinKind.UInt64:
                case BuiltinKind.Float32:
                case BuiltinKind.Float64:
                case BuiltinKind.String:
                    w.Assign(id, expr => expr.Call("buffer_read", buf, GmlBufCode(new IrType.Builtin(kind))));
                    return;

                // Buffer/function are not read directly from ret buffer
                // (buffers are queued; functions come through dispatcher system)
                default:
                    throw new NotSupportedException($"GML emitter: builtin read kind {kind} not supported.");
            }
        }

        private static void WriteOptional(GmlEmitterContext ctx, IIrTypeEnumResolver enums, GmlWriter w, string id, IrType inner, string buf, string where)
        {
            w.If($"is_undefined({id})", thenBody =>
            {
                thenBody.Call("buffer_write", buf, "buffer_bool", "false").Line(";");
            }, elseBody =>
            {
                elseBody.Call("buffer_write", buf, "buffer_bool", "true").Line(";");
                WriteValue(ctx, enums, elseBody, id, inner, buf, where);
            });
        }

        private static void ReadOptional(IIrTypeEnumResolver enums, GmlWriter w, string id, IrType inner, string buf)
        {
            w.If($"buffer_read({buf}, buffer_bool)", thenBody =>
            {
                ReadValue(enums, thenBody, id, inner, buf);
            }, elseBody =>
            {
                elseBody.Assign(id, "undefined");
            });
        }

        private static string EmitCheck(string id, IrType t, string where = "_where")
        {
            // Arrays
            if (t is IrType.Array a)
            {
                return a.FixedLength is null
                    ? $"if (!is_array({id})) show_error($\"{{{where}}} :: {id} expected array\", true);"
                    : $"if (!is_array({id}) || (array_length({id}) != {a.FixedLength})) show_error($\"{{{where}}} :: {id} expected array (size {a.FixedLength})\", true);";
            }

            // Nullable is checked at the optional wrapper level (undefined/present)
            if (t is IrType.Nullable)
                return string.Empty;

            // Builtins / Named
            return t switch
            {
                IrType.Builtin { Kind: BuiltinKind.String } =>
                    $"if (!is_string({id})) show_error($\"{{{where}}} :: {id} expected string\", true);",

                IrType.Builtin { Kind: BuiltinKind.Bool } =>
                    $"if (!is_bool({id})) show_error($\"{{{where}}} :: {id} expected bool\", true);",

                IrType.Builtin { Kind: BuiltinKind.Buffer } =>
                    $"if (!buffer_exists({id})) show_error($\"{{{where}}} :: {id} expected Id.Buffer\", true);",

                IrType.Builtin { Kind: BuiltinKind.Pointer } =>
                    $"if (!is_ptr({id})) show_error($\"{{{where}}} :: {id} expected ptr\", true);",

                IrType.Builtin { Kind: BuiltinKind.Function } =>
                    $"if (!is_callable({id})) show_error($\"{{{where}}} :: {id} expected callable type\", true);",

                // numeric builtins
                IrType.Builtin
                {
                    Kind: BuiltinKind.Int8 or BuiltinKind.UInt8
                                   or BuiltinKind.Int16 or BuiltinKind.UInt16
                                   or BuiltinKind.Int32 or BuiltinKind.UInt32
                                   or BuiltinKind.Int64 or BuiltinKind.UInt64
                                   or BuiltinKind.Float32 or BuiltinKind.Float64
                } =>
                    $"if (!is_numeric({id})) show_error($\"{{{where}}} :: {id} expected number\", true);",

                // Any* are marshaled by core; accept anything
                IrType.Builtin { Kind: BuiltinKind.Any or BuiltinKind.AnyArray or BuiltinKind.AnyMap } =>
                    string.Empty,

                IrType.Named { Kind: NamedKind.Struct, Name: var name } =>
                    $"if ({id}.__uid != {StringHash.ToUInt32(name)}) show_error($\"{{{where}}} :: {id} expected {name}\", true);",

                // Enums in GML surface are usually strings or numbers.
                // We don't enforce enum literals, just type correctness in WriteValue for underlying.
                IrType.Named { Kind: NamedKind.Enum } =>
                    string.Empty,

                _ => string.Empty
            };
        }

        private static string GmlBufCode(IrType t)
        {
            // only builtins (and enum underlying which must be builtin)
            if (t is not IrType.Builtin b)
                throw new NotSupportedException($"GML buffer code: expected builtin type, got {t.ToDebugString()}");

            return b.Kind switch
            {
                BuiltinKind.Int64 or BuiltinKind.UInt64 => "buffer_u64",

                BuiltinKind.Int32 => "buffer_s32",
                BuiltinKind.UInt32 => "buffer_u32",

                BuiltinKind.Int16 => "buffer_s16",
                BuiltinKind.UInt16 => "buffer_u16",

                BuiltinKind.Int8 => "buffer_s8",
                BuiltinKind.UInt8 => "buffer_u8",

                BuiltinKind.Bool => "buffer_bool",
                BuiltinKind.Float32 => "buffer_f32",
                BuiltinKind.Float64 => "buffer_f64",

                // length+payload is handled separately, but buffer_write/read still use this
                BuiltinKind.String => "buffer_string",

                // function handles and buffers are passed as u64 handles
                BuiltinKind.Function => "buffer_u64",
                BuiltinKind.Pointer => "buffer_u64",
                BuiltinKind.Buffer => "buffer_u64",

                _ => throw new NotSupportedException($"GML buffer code: builtin {b.Kind} not supported.")
            };
        }

        private static string JsDocType(IrType t)
        {
            if (t is IrType.Builtin and { Kind: BuiltinKind.Buffer }) return "Id.Buffer";

            return DocEmitter.JsDocType(t);
        }
    }
}
