using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dibix.Sdk.CodeGeneration.CSharp;

namespace Dibix.Sdk.CodeGeneration
{
    internal sealed class DaoExecutorWriter : ArtifactWriterBase
    {
        #region Fields
        private const string ConstantSuffix = "CommandText";
        private const string MethodPrefix = "";//"Execute";
        private readonly ICollection<SqlStatementDefinition> _schemas;
        #endregion

        #region Properties
        public override string LayerName => CodeGeneration.LayerName.Data;
        public override string RegionName => "Accessor";
        #endregion

        #region Constructor
        public DaoExecutorWriter(CodeGenerationModel model, CodeGenerationOutputFilter outputFilter)
        {
            _schemas = model.GetSchemas(outputFilter)
                            .OfType<SqlStatementDefinition>()
                            .ToArray();
        }
        #endregion

        #region Overrides
        public override bool HasContent(CodeGenerationModel model) => _schemas.Any();

        public override void Write(CodeGenerationContext context)
        {
            context.AddUsing("Dibix");

            var namespaceGroups = _schemas.GroupBy(x => x.AbsoluteNamespace).OrderBy(x => x.Key).ToArray();

            for (int i = 0; i < namespaceGroups.Length; i++)
            {
                IGrouping<string, SqlStatementDefinition> namespaceGroup = namespaceGroups[i];
                CSharpStatementScope scope = /*namespaceGroup.Key != null ? */context.Namespace(namespaceGroup.Key) /* : context.Output*/;
                IList<SqlStatementDefinition> statementDescriptors = namespaceGroup.OrderBy(x => x.DefinitionName).ToArray();

                // Class
                ICollection<CSharpAnnotation> annotations = new Collection<CSharpAnnotation> { new CSharpAnnotation("DatabaseAccessor") };
                CSharpClass @class = scope.AddClass(context.Model.DefaultClassName, CSharpModifiers.Public | CSharpModifiers.Static, annotations);

                // Command text constants
                AddCommandTextConstants(@class, context, statementDescriptors);

                // Execution methods
                @class.AddSeparator();
                AddExecutionMethods(@class, context, statementDescriptors);

                if (i + 1 < namespaceGroups.Length)
                    context.AddSeparator();
            }
        }
        #endregion

        #region Private Methods
        private static void AddCommandTextConstants(CSharpClass @class, CodeGenerationContext context, IList<SqlStatementDefinition> definitions)
        {
            for (int i = 0; i < definitions.Count; i++)
            {
                SqlStatementDefinition definition = definitions[i];
                //@class.AddComment(String.Concat("file:///", definition.SourcePath.Replace(" ", "%20").Replace(@"\", "/")), false);
                @class.AddComment(definition.DefinitionName, false);
                @class.AddField(name: String.Concat(definition.DefinitionName, ConstantSuffix)
                              , type: "string"
                              , value: new CSharpStringValue(definition.Statement.Content, context.Model.CommandTextFormatting == CommandTextFormatting.MultiLine)
                              , modifiers: CSharpModifiers.Private | CSharpModifiers.Const);

                if (i + 1 < definitions.Count)
                    @class.AddSeparator();
            }
        }

        private static void AddExecutionMethods(CSharpClass @class, CodeGenerationContext context, IList<SqlStatementDefinition> definitions)
        {
            for (int i = 0; i < definitions.Count; i++)
            {
                SqlStatementDefinition definition = definitions[i];

                string methodName = String.Concat(MethodPrefix, definition.DefinitionName);
                if (definition.Async)
                    methodName = $"{methodName}Async";

                string resultTypeName = ResolveTypeName(definition, context);
                string returnTypeName = DetermineReturnTypeName(definition, resultTypeName, context);

                CSharpModifiers modifiers = CSharpModifiers.Public | CSharpModifiers.Static;
                if (definition.Async)
                    modifiers |= CSharpModifiers.Async;

                CSharpMethod method = @class.AddMethod(name: methodName
                                                     , returnType: returnTypeName
                                                     , body: GenerateMethodBody(definition, resultTypeName, context)
                                                     , isExtension: true
                                                     , modifiers: modifiers);
                method.AddParameter("databaseAccessorFactory", "IDatabaseAccessorFactory");

                if (definition.GenerateInputClass)
                    method.AddParameter("input", $"{definition.DefinitionName}{DaoExecutorInputClassWriter.InputTypeSuffix}", new CSharpAnnotation("InputClass"));
                else
                {
                    foreach (SqlQueryParameter parameter in definition.Parameters.OrderBy(x => x.DefaultValue != null))
                    {
                        ParameterKind parameterKind = parameter.IsOutput ? ParameterKind.Out : ParameterKind.Value;
                        CSharpValue defaultValue = parameter.DefaultValue != null ? context.BuildDefaultValueLiteral(parameter.DefaultValue) : null;
                        method.AddParameter(parameter.Name, context.ResolveTypeName(parameter.Type), defaultValue, parameterKind);
                    }
                }

                context.AddUsing<Action<object>>();
                method.AddParameter("configure", "Action<DatabaseAccessorOptions>", new CSharpValue("null"));

                if (definition.Async)
                {
                    context.AddUsing<CancellationToken>();
                    method.AddParameter("cancellationToken", nameof(CancellationToken), new CSharpValue("default"));
                }

                if (i + 1 < definitions.Count)
                    @class.AddSeparator();
            }
        }

        private static string DetermineReturnTypeName(SqlStatementDefinition definition, string resultTypeName, CodeGenerationContext context)
        {
            // The result, or the ETag of the client's representation, if the statement reports 'Not Modified' via its '/* @NotModified */' output parameter
            if (definition.NotModifiedParameter != null)
                resultTypeName = $"ETagResult<{resultTypeName}>";

            if (!definition.Async)
                return resultTypeName;

            context.AddUsing<Task>();
            StringBuilder sb = new StringBuilder(nameof(Task));
            if (definition.ResultType != null)
                sb.Append('<')
                  .Append(resultTypeName)
                  .Append('>');

            string returnTypeName = sb.ToString();
            return returnTypeName;
        }

        private static string ResolveTypeName(SqlStatementDefinition definition, CodeGenerationContext context)
        {
            if (definition.IsGridResult())
                return GetComplexTypeName(definition, context);

            return context.ResolveTypeName(definition.ResultType);
        }

        private static string GenerateMethodBody(SqlStatementDefinition definition, string resultTypeName, CodeGenerationContext context)
        {
            StringWriter writer = new StringWriter();
            string resultVariableName = "result";

            if (definition.Parameters.Any(x => x.Name == resultVariableName))
                resultVariableName = $"_{resultVariableName}";

            WriteGuardChecks(definition, context, writer);

            WriteAccessorInitialization(definition, writer);

            WriteParameters(writer, definition, context);

            WriteExecutor(writer, definition, resultTypeName, context, resultVariableName);

            WriteOutputParameterAssignment(writer, definition);

            WriteReturn(writer, definition, resultTypeName, resultVariableName);

            return writer.ToString();
        }

        private static void WriteGuardChecks(SqlStatementDefinition definition, CodeGenerationContext context, StringWriter writer)
        {
            if (!context.WriteGuardChecks)
                return;

            ICollection<SqlQueryParameter> guardParameters = definition.Parameters.Where(x => x.Check != ContractCheck.None).ToArray();
            foreach (SqlQueryParameter parameter in guardParameters)
                WriteGuardCheck(writer, parameter.Check, parameter.Name);

            if (guardParameters.Any())
                writer.WriteLine();
        }

        private static void WriteGuardCheck(StringWriter writer, ContractCheck mode, string parameterName)
        {
            writer.Write("Guard.Is");
            switch (mode)
            {
                case ContractCheck.None:
                    break;
                case ContractCheck.NotNull:
                case ContractCheck.NotNullOrEmpty:
                    writer.WriteRaw(mode);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
            writer.WriteRaw('(')
                  .WriteRaw(parameterName)
                  .WriteRaw(", \"")
                  .WriteRaw(parameterName)
                  .WriteRaw("\");")
                  .WriteLine();
        }

        private static void WriteAccessorInitialization(SqlStatementDefinition definition, StringWriter writer)
        {
            string accessorParameterName = "configure";
            if (definition.Unbuffered)
            {
                writer.WriteLine("""
                                 DatabaseAccessorOptions options = new DatabaseAccessorOptions();
                                 configure?.Invoke(options);
                                 options.BufferResult ??= false;
                                 """);
                accessorParameterName = "options";
            }

            writer.Write($"using IDatabaseAccessor accessor = databaseAccessorFactory.Create(\"{definition.DefinitionName}\", {accessorParameterName});");
        }

        private static void WriteParameters(StringWriter writer, SqlStatementDefinition definition, CodeGenerationContext context)
        {
            if (!HasParameters(definition))
                return;

            writer.WriteLine()
                  .WriteLine("ParametersVisitor @params = accessor.Parameters()")
                  .SetTemporaryIndent(36);

            IList<SqlQueryParameter> templateParameters = definition.Parameters.Where(x => !x.HasParameterOptions()).ToArray();
            bool hasImplicitParameters = definition.GenerateInputClass || templateParameters.Any();

            if (hasImplicitParameters)
            {
                writer.Write(".SetFromTemplate(");

                if (definition.GenerateInputClass)
                {
                    writer.WriteRaw("input");
                }
                else
                {
                    writer.WriteLineRaw("new")
                          .WriteLine("{")
                          .PushIndent();

                    for (int i = 0; i < templateParameters.Count; i++)
                    {
                        SqlQueryParameter parameter = templateParameters[i];
                        if (parameter.HasParameterOptions())
                            continue;

                        CSharpStatement.WriteIdentifier(writer, parameter.Name);

                        if (i + 1 < templateParameters.Count)
                            writer.WriteRaw(",");

                        writer.WriteLine();
                    }

                    writer.PopIndent()
                          .Write("}");
                }

                writer.WriteLineRaw(")");
            }

            if (!definition.GenerateInputClass)
            {
                foreach (SqlQueryParameter parameter in definition.Parameters)
                {
                    if (!parameter.HasParameterOptions())
                        continue;

                    string methodName = GetSetParameterMethodName(parameter.Type);
                    writer.Write($".{methodName}(nameof({parameter.Name}), ");

                    int? stringSize = parameter.Type.GetStringSize();
                    if (parameter.IsOutput)
                    {
                        string clrTypeName = context.ResolveTypeName(parameter.Type);
                        writer.WriteRaw($"out IOutParameter<{clrTypeName}> {parameter.Name}Output");
                    }
                    else
                    {
                        writer.WriteRaw($"{parameter.Name}");

                        if (stringSize != null)
                            writer.WriteRaw($", size: {stringSize}");

                        if (parameter.Obfuscate)
                            writer.WriteRaw(", obfuscate: true");
                    }

                    writer.WriteLineRaw(")");
                }
            }

            // Not exposed as a method parameter, therefore the name is written as a literal instead of using nameof
            if (definition.NotModifiedParameter != null)
            {
                string parameterName = definition.NotModifiedParameter.Name;
                writer.WriteLine($".SetNotModified(\"{parameterName}\", out IOutParameter<string> {parameterName}Output)");
            }

            writer.Write(".Build();")
                  .ResetTemporaryIndent();
        }

        private static void WriteExecutor(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, CodeGenerationContext context, string resultVariableName)
        {
            bool hasOutputParameters = definition.Parameters.Any(x => x.IsOutput);

            switch (definition.Results.Count)
            {
                // GridReader
                case > 1:
                    WriteMultiGridResult(writer, definition, resultTypeName, hasOutputParameters, context, resultVariableName);
                    break;

                // Execute
                case < 1:
                    WriteNoResult(writer, definition, context);
                    break;

                // Query<T>/QuerySingle<T>/etc.
                default:
                    WriteSingleResult(writer, definition, resultTypeName, hasOutputParameters, context, resultVariableName);
                    break;
            }
        }

        private static void WriteSingleResult(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, bool hasOutputParameters, CodeGenerationContext context, string resultVariableName)
        {
            SqlQueryResult singleResult = definition.Results.Single();
            bool isGridResult = singleResult?.Name != null;

            if (isGridResult)
            {
                WriteSingleGridResult(writer, definition, resultTypeName, singleResult, hasOutputParameters, context, resultVariableName);
            }
            else
            {
                WriteSingleResult(writer, definition, resultTypeName, singleResult, context, resultVariableName);
            }
        }

        private static void WriteSingleGridResult(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, SqlQueryResult singleResult, bool hasOutputParameters, CodeGenerationContext context, string resultVariableName)
        {
            WriteComplexResultInitializer(writer, definition, resultTypeName, hasOutputParameters, resultVariableName);
            WriteComplexResultAssignment(writer, definition, singleResult, context, isFirstResult: true, resultVariableName, valueWriter: WriteSimpleMethodCall);
        }

        private static void WriteSingleResult(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, SqlQueryResult singleResult, CodeGenerationContext context, string resultVariableName)
        {
            writer.WriteLine()
                  .WriteRaw($"{resultTypeName} {resultVariableName} = ");
            WriteSimpleMethodCall(writer, definition, singleResult, context);
            writer.WriteRaw(";");
        }

        private static void WriteNoResult(StringWriter writer, SqlStatementDefinition definition, CodeGenerationContext context)
        {
            writer.WriteLine();
            WriteSimpleMethodCall(writer, definition, singleResult: null, context);
            writer.WriteRaw(";");
        }

        private static void WriteSimpleMethodCall(StringWriter writer, SqlStatementDefinition definition, SqlQueryResult singleResult, CodeGenerationContext context)
        {
            string methodName = GetExecutorMethodName(definition, singleResult);
            WriteMethodCall(writer, definition, methodName, singleResult, context);
        }

        private static void WriteMultiGridResult(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, bool hasOutputParameters, CodeGenerationContext context, string resultVariableName)
        {
            writer.WriteLine();

            if (hasOutputParameters)
                writer.WriteLineRaw($"{resultTypeName} {resultVariableName};");

            writer.Write("using IMultipleResultReader reader = ");

            WriteMethodCall(writer, definition, "QueryMultiple", null, context);

            writer.WriteRaw(";");

            WriteNotModifiedCheck(writer, definition, resultTypeName);

            WriteComplexResultBody(writer, definition, resultTypeName, hasOutputParameters, context, resultVariableName);
        }

        // A statement, that reports 'Not Modified' via its '/* @NotModified */' output parameter, skips its results using RETURN.
        // Therefore, the results must not be read, if none were returned.
        private static void WriteNotModifiedCheck(StringWriter writer, SqlStatementDefinition definition, string resultTypeName)
        {
            if (definition.NotModifiedParameter == null)
                return;

            ICollection<SqlQueryParameter> outputParameters = definition.GenerateInputClass ? [] : definition.Parameters.Where(x => x.IsOutput).ToArray();
            string returnStatement = $"return ETagResult<{resultTypeName}>.Create(value: default, {definition.NotModifiedParameter.Name}Output.Result);";

            writer.WriteLine()
                  .WriteLine()
                  .WriteLine("if (reader.IsConsumed)");

            if (!outputParameters.Any())
            {
                writer.PushIndent()
                      .WriteLine(returnStatement)
                      .PopIndent();
                return;
            }

            writer.WriteLine("{")
                  .PushIndent();

            foreach (SqlQueryParameter parameter in outputParameters)
                writer.WriteLine($"{parameter.Name} = {parameter.Name}Output.Result;");

            writer.WriteLine(returnStatement)
                  .PopIndent()
                  .WriteLine("}");
        }

        private static void WriteComplexResultBody(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, bool hasOutputParameters, CodeGenerationContext context, string resultVariableName)
        {
            WriteComplexResultInitializer(writer, definition, resultTypeName, hasOutputParameters, resultVariableName);

            bool performNullCheck = false;
            for (int i = 0; i < definition.Results.Count; i++)
            {
                SqlQueryResult result = definition.Results[i];
                bool isFirstResult = i == 0;
                bool isLastResult = i + 1 == definition.Results.Count;

                if (!isFirstResult)
                    writer.WriteLine();

                WriteComplexResultAssignment(writer, definition, result, context, isFirstResult, resultVariableName, WriteGridReaderMethodCall);

                // Make sure subsequent results are not merged, when the root result returned null
                if (isFirstResult)
                    performNullCheck = definition.MergeGridResult && result.ResultMode == SqlQueryResultMode.SingleOrDefault;

                if (!performNullCheck)
                    continue;

                if (!hasOutputParameters)
                {
                    if (isFirstResult)
                    {
                        writer.WriteLine()
                              .WriteLine($"if ({resultVariableName} == null)")
                              .PushIndent()
                              .WriteLine("return null;")
                              .PopIndent();
                    }
                    continue;
                }

                if (isFirstResult)
                {
                    writer.WriteLine()
                          .WriteLine($"if ({resultVariableName} != null)")
                          .Write("{")
                          .PushIndent();
                }

                if (isLastResult)
                {
                    writer.PopIndent()
                          .WriteLine()
                          .Write("}");
                }
            }
        }

        private static void WriteComplexResultInitializer(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, bool hasOutputParameter, string resultVariableName)
        {
            writer.WriteLine()
                  .WriteIndent();

            if (!hasOutputParameter)
            {
                writer.WriteRaw(resultTypeName)
                      .WriteRaw(" ");
            }

            writer.WriteRaw($"{resultVariableName} = ");

            if (!definition.MergeGridResult)
            {
                writer.WriteRaw("new ")
                      .WriteRaw(resultTypeName)
                      .WriteLineRaw("();");
            }
        }

        private static void WriteComplexResultAssignment(StringWriter writer, SqlStatementDefinition definition, SqlQueryResult result, CodeGenerationContext context, bool isFirstResult, string resultVariableName, Action<StringWriter, SqlStatementDefinition, SqlQueryResult, CodeGenerationContext> valueWriter)
        {
            bool isEnumerable = result.ResultMode == SqlQueryResultMode.Many;
            if (!isFirstResult || !definition.MergeGridResult)
                writer.Write($"{resultVariableName}.{result.Name.Value}{(isEnumerable ? ".ReplaceWith(" : " = ")}");

            valueWriter(writer, definition, result, context);

            if (isEnumerable && (!isFirstResult || !definition.MergeGridResult))
                writer.WriteRaw(')'); // ReplaceWith

            writer.WriteRaw(";");
        }

        private static void WriteGridReaderMethodCall(StringWriter writer, SqlStatementDefinition definition, SqlQueryResult result, CodeGenerationContext context)
        {
            if (definition.Async)
                writer.WriteRaw("await ");

            writer.WriteRaw("reader.")
                  .WriteRaw(GetMultipleResultReaderMethodName(result.ResultMode));

            if (definition.Async)
                writer.WriteRaw("Async");

            WriteGenericTypeArguments(writer, result, context);

            ICollection<string> parameters = new Collection<string>();

            AppendMultiMapParameters(result, parameters, context);

            WriteMethodParameters(writer, parameters);

            if (definition.Async)
                writer.WriteRaw(".ConfigureAwait(false)");
        }

        private static void WriteMethodCall(StringWriter writer, SqlStatementDefinition definition, string methodName, SqlQueryResult singleResult, CodeGenerationContext context)
        {
            if (definition.Async)
                writer.WriteRaw("await ");

            writer.WriteRaw("accessor.")
                  .WriteRaw(methodName);

            if (singleResult?.ProjectToType != null)
                writer.WriteRaw("Projection");

            if (definition.Async)
                writer.WriteRaw("Async");

            if (singleResult != null && definition.FileResult == null)
                WriteGenericTypeArguments(writer, singleResult, context);

            ICollection<string> parameters = new Collection<string>();

            context.AddUsing<CommandType>();

            parameters.Add($"{definition.DefinitionName}{ConstantSuffix}");
            parameters.Add($"{nameof(CommandType)}.{definition.Statement.CommandType}");
            parameters.Add(HasParameters(definition) ? "@params" : "ParametersVisitor.Empty");

            if (singleResult != null)
                AppendMultiMapParameters(singleResult, parameters, context);

            if (definition.Async)
                parameters.Add("cancellationToken");

            WriteMethodParameters(writer, parameters);

            if (definition.Async)
                writer.WriteRaw(".ConfigureAwait(false)");
        }

        private static void WriteGenericTypeArguments(StringWriter writer, SqlQueryResult result, CodeGenerationContext context)
        {
            writer.WriteRaw('<')
                  .WriteRaw(context.ResolveTypeName(result.ReturnType, enumerableBehavior: EnumerableBehavior.None))
                  .WriteRaw('>');
        }

        private static void AppendMultiMapParameters(SqlQueryResult result, ICollection<string> parameters, CodeGenerationContext context)
        {
            if (result.Types.Count > 1)
            {
                if (!String.IsNullOrEmpty(result.Converter))
                    parameters.Add(result.Converter);

                parameters.Add($"new[] {{ {String.Join(", ", result.Types.Select(x => $"typeof({context.ResolveTypeName(x, enumerableBehavior: EnumerableBehavior.None)})"))} }}");
                parameters.Add($"\"{result.SplitOn}\"");
            }
        }

        private static void WriteMethodParameters(StringWriter writer, IEnumerable<string> parameters)
        {
            writer.WriteRaw('(')
                  .WriteRaw(String.Join(", ", parameters))
                  .WriteRaw(')');
        }

        private static void WriteOutputParameterAssignment(StringWriter writer, SqlStatementDefinition definition)
        {
            if (definition.GenerateInputClass)
                return;

            foreach (SqlQueryParameter parameter in definition.Parameters.Where(parameter => parameter.IsOutput))
            {
                writer.WriteLine();
                writer.Write($"{parameter.Name} = {parameter.Name}Output.Result;");
            }
        }

        private static void WriteReturn(StringWriter writer, SqlStatementDefinition definition, string resultTypeName, string variableName)
        {
            if (!definition.Results.Any())
                return;

            writer.WriteLine()
                  .Write("return ")
                  .Write(definition.NotModifiedParameter != null ? $"ETagResult<{resultTypeName}>.Create({variableName}, {definition.NotModifiedParameter.Name}Output.Result);" : $"{variableName};");
        }

        private static bool HasParameters(SqlStatementDefinition definition) => definition.Parameters.Any() || definition.NotModifiedParameter != null;

        private static string GetExecutorMethodName(SqlStatementDefinition definition, SqlQueryResult singleResult)
        {
            if (definition.FileResult != null && definition.IsJsonFileResult == null)
            {
                return "QueryFile";
            }

            if (singleResult != null)
            {
                return GetExecutorMethodName(singleResult.ResultMode);
            }

            return "Execute";
        }
        private static string GetExecutorMethodName(SqlQueryResultMode mode)
        {
            switch (mode)
            {
                case SqlQueryResultMode.Many: return "QueryMany";
                case SqlQueryResultMode.Single: return "QuerySingle";
                case SqlQueryResultMode.SingleOrDefault: return "QuerySingleOrDefault";
                default: throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
        }

        private static string GetMultipleResultReaderMethodName(SqlQueryResultMode mode)
        {
            switch (mode)
            {
                case SqlQueryResultMode.Many: return "ReadMany";
                case SqlQueryResultMode.Single: return "ReadSingle";
                case SqlQueryResultMode.SingleOrDefault: return "ReadSingleOrDefault";
                default: throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
        }

        private static string GetSetParameterMethodName(TypeReference typeReference)
        {
            switch (typeReference)
            {
                case PrimitiveTypeReference primitiveTypeReference: return GetSetParameterMethodName(primitiveTypeReference.Type);
                default: throw new ArgumentOutOfRangeException(nameof(typeReference), typeReference, null);
            }
        }
        private static string GetSetParameterMethodName(PrimitiveType dataType)
        {
            switch (dataType)
            {
                case PrimitiveType.Boolean: return "SetBoolean";
                case PrimitiveType.Byte: return "SetByte";
                case PrimitiveType.Int16: return "SetInt16";
                case PrimitiveType.Int32: return "SetInt32";
                case PrimitiveType.Int64: return "SetInt64";
                case PrimitiveType.Float: return "SetSingle";
                case PrimitiveType.Double: return "SetDouble";
                case PrimitiveType.Decimal: return "SetDecimal";
                case PrimitiveType.Binary: return "SetBytes";
                case PrimitiveType.Date: return "SetDate";
                case PrimitiveType.Time: return "SetTime";
                case PrimitiveType.DateTime: return "SetDateTime";
                case PrimitiveType.String: return "SetString";
                case PrimitiveType.UUID: return "SetGuid";
                case PrimitiveType.Xml: return "SetXml";
                default: throw new ArgumentOutOfRangeException(nameof(dataType), dataType, null);
            }
        }

        private static string GetComplexTypeName(SqlStatementDefinition definition, CodeGenerationContext context)
        {
            if (!(definition.ResultType is SchemaTypeReference schemaTypeReference))
                throw new InvalidOperationException($"Unexpected result type for grid result: {definition.ResultType}");

            if (definition.GenerateResultClass)
            {
                ObjectSchema schema = (ObjectSchema)context.GetSchema(schemaTypeReference);
                return schema != null ? $"{schema.AbsoluteNamespace}.{schema.DefinitionName}" : null;
            }

            return schemaTypeReference.Key;
        }
        #endregion
    }
}