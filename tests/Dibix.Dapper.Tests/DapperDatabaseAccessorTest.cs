using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Dibix.Dapper.Tests
{
    [TestClass]
    public sealed class DapperDatabaseAccessorTest : DapperTestBase
    {
        [TestMethod]
        public Task QueryMany_WithSqlVariantParameter_SqlErrorIsPreserved_Issue_272() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT CAST(@v AS INT); THROW 50123, N'x', 1";
            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetFromTemplate(new { v = (object)5 })
                                                   .Build();
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QueryMany<int>(commandText, CommandType.Text, parameters));
            Assert.AreEqual(50123, exception.SqlErrorNumber);
            Assert.IsInstanceOfType<SqlException>(exception.InnerException);
            Assert.AreEqual("DECLARE @v SQL_VARIANT = 5", exception.TSqlDebugStatement);
        });

        [TestMethod]
        public Task QueryMany_WithNullStructuredParameter_SqlErrorIsPreserved_Issue_272() => ExecuteTest(accessor =>
        {
            const string commandText = "THROW 50123, N'x', 1";
            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetStructured("t", null!)
                                                   .Build();
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QueryMany<int>(commandText, CommandType.Text, parameters));
            Assert.AreEqual(50123, exception.SqlErrorNumber);
            Assert.IsInstanceOfType<SqlException>(exception.InnerException);
            Assert.AreEqual("DECLARE @t SQL_VARIANT = NULL", exception.TSqlDebugStatement);
        });

        [TestMethod]
        public Task QueryMany_WithParameterThatCannotBeFormatted_OriginalErrorIsPreserved_Issue_272() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetFromTemplate(new { v = (object)new UnformattableValue() })
                                                   .Build();
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QueryMany<int>("SELECT @v", CommandType.Text, parameters));
            Assert.IsInstanceOfType<ArgumentException>(exception.InnerException); // No mapping exists from object type UnformattableValue
            Assert.AreEqual("-- <FAILED TO COLLECT: System.NotSupportedException: Not formattable>", exception.ParameterDump);
            Assert.AreEqual("-- <FAILED TO COLLECT: System.NotSupportedException: Not formattable>", exception.TSqlDebugStatement);
        });

        [TestMethod]
        public Task QueryManyAsync_WithCancelledToken_ThrowsOperationCanceledException_Issue_273() => ExecuteTest(async accessor =>
        {
            using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
            cancellationTokenSource.Cancel();
            OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(() => accessor.QueryManyAsync<int>("SELECT 1", CommandType.Text, ParametersVisitor.Empty, cancellationTokenSource.Token)).ConfigureAwait(false);
            Assert.AreEqual(cancellationTokenSource.Token, exception.CancellationToken);
        });

        [TestMethod]
        public Task QueryManyAsync_CancelledWhileRunning_ThrowsOperationCanceledException_Issue_273() => ExecuteTest(async accessor =>
        {
            using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(() => accessor.QueryManyAsync<int>("WAITFOR DELAY '00:00:20'; SELECT 1", CommandType.Text, ParametersVisitor.Empty, cancellationTokenSource.Token)).ConfigureAwait(false);
            Assert.AreEqual(cancellationTokenSource.Token, exception.CancellationToken);
            Assert.IsInstanceOfType<SqlException>(exception.InnerException);
        });

        [TestMethod]
        public Task ReadManyAsync_CancelledWhileRunning_ThrowsOperationCanceledException_Issue_273() => ExecuteTest(async accessor =>
        {
            // NOWAIT flushes the first result to the client, before the statement is blocked
            const string commandText = "SELECT 1; RAISERROR(N'', 0, 1) WITH NOWAIT; WAITFOR DELAY '00:00:20'; SELECT 2";
            using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
            using IMultipleResultReader reader = await accessor.QueryMultipleAsync(commandText, CommandType.Text, ParametersVisitor.Empty, cancellationTokenSource.Token).ConfigureAwait(false);
            cancellationTokenSource.CancelAfter(TimeSpan.FromSeconds(1));
            OperationCanceledException exception = await Assert.ThrowsAsync<OperationCanceledException>(() => reader.ReadManyAsync<int>()).ConfigureAwait(false);
            Assert.AreEqual(cancellationTokenSource.Token, exception.CancellationToken);
        });

        [TestMethod]
        public Task QueryManyAsync_WithSqlErrorAndCancelledToken_ThrowsDatabaseAccessException_Issue_273() => ExecuteTest(async accessor =>
        {
            using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
            cancellationTokenSource.Cancel();
            // The multi-map overload of Dapper does not support cancellation, therefore the statement is executed and fails with an actual SQL error
            DatabaseAccessException exception = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(() => accessor.QueryManyAsync<object>("THROW 50123, N'Oops', 1", CommandType.Text, ParametersVisitor.Empty, [typeof(object), typeof(object)], "id", cancellationTokenSource.Token)).ConfigureAwait(false);
            Assert.AreEqual(50123, exception.SqlErrorNumber);
        });

        [TestMethod]
        public Task QuerySingleAsync_WithMultipleRows_ThrowsException() => ExecuteTest(async accessor =>
        {
            const string commandText = "SELECT 1 UNION ALL SELECT 2";
            DatabaseAccessException exception = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(() => accessor.QuerySingleAsync<int>(commandText, CommandType.Text, ParametersVisitor.Empty, default)).ConfigureAwait(false);
            AssertEqual("""
                            Sequence contains more than one element
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsMoreThanOneElement, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task QuerySingle_WithNoRows_ThrowsException() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT 1 WHERE 1 = 2";
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QuerySingle<int>(commandText, CommandType.Text, ParametersVisitor.Empty));
            AssertEqual("""
                            Sequence contains no elements
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsNoElements, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task QuerySingleOrDefaultAsync_WithMultipleRows_ThrowsException() => ExecuteTest(async accessor =>
        {
            const string commandText = "SELECT 1 UNION ALL SELECT 2";
            DatabaseAccessException exception = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(() => accessor.QuerySingleOrDefaultAsync<int>(commandText, CommandType.Text, ParametersVisitor.Empty, default)).ConfigureAwait(false);
            AssertEqual("""
                            Sequence contains more than one element
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsMoreThanOneElement, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task ReadSingleAsync_WithMultipleRows_ThrowsException() => ExecuteTest(async accessor =>
        {
            const string commandText = "SELECT 1 SELECT 1 UNION ALL SELECT 2";
            using IMultipleResultReader reader = await accessor.QueryMultipleAsync(commandText, CommandType.Text, ParametersVisitor.Empty, default).ConfigureAwait(false);
            _ = await reader.ReadSingleAsync<int>().ConfigureAwait(false);
            DatabaseAccessException exception = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(async () => await reader.ReadSingleAsync<int>().ConfigureAwait(false)).ConfigureAwait(false);
            AssertEqual("""
                            Sequence contains more than one element
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsMoreThanOneElement, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task ReadSingle_WithNoRows_ThrowsException() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT 1 SELECT 1 WHERE 1 = 2";
            using IMultipleResultReader reader = accessor.QueryMultiple(commandText, CommandType.Text, ParametersVisitor.Empty);
            _ = reader.ReadSingle<int>();
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => reader.ReadSingle<int>());
            AssertEqual("""
                            Sequence contains no elements
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsNoElements, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task ReadSingleOrDefaultAsync_WithMultipleRows_ThrowsException() => ExecuteTest(async accessor =>
        {
            const string commandText = "SELECT 1 SELECT 1 UNION ALL SELECT 2";
            using IMultipleResultReader reader = accessor.QueryMultiple(commandText, CommandType.Text, ParametersVisitor.Empty);
            _ = reader.ReadSingle<int>();
            DatabaseAccessException exception = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(() => reader.ReadSingleOrDefaultAsync<int>()).ConfigureAwait(false);
            AssertEqual("""
                            Sequence contains more than one element
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsMoreThanOneElement, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task ReadManyAsync_WithSqlError_ThrowsDatabaseAccessException() => ExecuteTest(async accessor =>
        {
            const string commandText = "SELECT 1; THROW 50123, N'Oops', 1";
            using IMultipleResultReader reader = await accessor.QueryMultipleAsync(commandText, CommandType.Text, ParametersVisitor.Empty, default).ConfigureAwait(false);
            DatabaseAccessException exception = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(() => reader.ReadManyAsync<int>()).ConfigureAwait(false);
            AssertEqual("""
                        Oops
                        CommandType: Text
                        CommandText: <Inline>
                        """, exception.Message, extension: "txt");
            Assert.AreEqual(50123, exception.SqlErrorNumber);
            Assert.IsInstanceOfType<SqlException>(exception.InnerException);
        });

        [TestMethod]
        public Task QuerySingleOrDefault_WithNoRows_ReturnsDefault() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT 1 WHERE 1 = 2";
            int result = accessor.QuerySingleOrDefault<int>(commandText, CommandType.Text, ParametersVisitor.Empty);
            Assert.AreEqual(default, result);
        });

        [TestMethod]
        public Task QueryFile_WithStreamParameter_IsAcceptedAsBinary() => ExecuteTest(accessor =>
        {
            byte[] data = { 1, 2 };
            const string commandText = "SELECT @data";
            byte[] result = accessor.QuerySingle<byte[]>(commandText, CommandType.Text, accessor.Parameters().SetFromTemplate(new
            {
                data = new MemoryStream(data)
            }).Build());
            AssertAreEqual(data.AsEnumerable(), result.AsEnumerable());
        });

        [TestMethod]
        public Task Execute_WithOutputParameter_OutputParameterValueIsReturned() => ExecuteTest(accessor =>
        {
            const string commandText = "[dbo].[_dibix_tests_sp1]";
            InputClass input = new InputClass();
            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetInt32("out1", out IOutParameter<int> out1)
                                                   .SetString("out3", out IOutParameter<string> out3)
                                                   .SetFromTemplate(input)
                                                   .Build();
            accessor.Execute(commandText, CommandType.StoredProcedure, parameters);
            Assert.AreEqual(5, out1.Result);
            Assert.IsNotNull(input.out2);
            Assert.IsTrue(input.out2.Result);
            Assert.AreEqual("x", out3.Result);
        });

        private sealed class InputClass
        {
            public IOutParameter<bool>? out2 { get; set; }
        }

        [TestMethod]
        public Task QueryMany_WithBinaryParameter_UsingTemplate_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT CAST(@binary AS NVARCHAR(MAX))";
            byte[] binary = Encoding.Unicode.GetBytes("Test");
            ParametersVisitor parameters = accessor.Parameters().SetFromTemplate(new { binary }).Build();
            string result = accessor.QuerySingle<string>(commandText, CommandType.Text, parameters);
            Assert.AreEqual("Test", result);
        });

        [TestMethod]
        public Task QueryMany_WithXElementParameter_UsingTemplate_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT [x].[v].value('@value', 'INT') FROM @xml.nodes(N'root/item') AS [x]([v])";
            XElement xml = XElement.Parse("<root><item value=\"1\" /><item value=\"2\" /></root>");
            ParametersVisitor parameters = accessor.Parameters().SetFromTemplate(new { xml }).Build();
            IList<byte> results = accessor.QueryMany<byte>(commandText, CommandType.Text, parameters).ToArray();
            Assert.HasCount(2, results);
            Assert.AreEqual((byte)1, results[0]);
            Assert.AreEqual((byte)2, results[1]);
        });

        [TestMethod]
        public Task QueryMany_WithXElementParameter_UsingTypedMethod_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT [x].[v].value('@value', 'INT') FROM @xml.nodes(N'root/item') AS [x]([v])";
            XElement xml = XElement.Parse("<root><item value=\"1\" /><item value=\"2\" /></root>");
            ParametersVisitor parameters = accessor.Parameters().SetXml(nameof(xml), xml).Build();
            IList<byte> results = accessor.QueryMany<byte>(commandText, CommandType.Text, parameters).ToArray();
            Assert.HasCount(2, results);
            Assert.AreEqual((byte)1, results[0]);
            Assert.AreEqual((byte)2, results[1]);
        });

        [TestMethod]
        public Task QueryMany_WithXElementResult_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT N'<xml/>'";
            XElement element = accessor.QuerySingle<XElement>(commandText, CommandType.Text, ParametersVisitor.Empty);
            Assert.AreEqual("<xml />", element.ToString());
        });

        [TestMethod]
        public Task QuerySingle_MissingColumnName_ThrowsException() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT 1";
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QuerySingle<Entity>(commandText, CommandType.Text, ParametersVisitor.Empty));
            AssertEqual("""
                            Column name was not specified, therefore it cannot be mapped to type 'Dibix.Dapper.Tests.Entity'
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
        });

        [TestMethod]
        public Task QuerySingle_InvalidColumnName_ThrowsException() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT 1 AS [idx]";
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QuerySingle<Entity>(commandText, CommandType.Text, ParametersVisitor.Empty));
            AssertEqual("""
                            Column 'idx' does not match a property on type 'Dibix.Dapper.Tests.Entity'
                            CommandType: Text
                            CommandText: <Inline>
                            """, exception.Message, extension: "txt");
        });

        [TestMethod]
        public Task QuerySingle_Success() => ExecuteTest(accessor =>
        {
            Debug.WriteLine($"Enter test method {nameof(QuerySingle_Success)}");
            const string commandText = $"""
                                        RAISERROR(N'Enter SQL command {nameof(QuerySingle_Success)}', 0, 1) WITH NOWAIT
                                        SELECT 1 AS [id]
                                        """;
            Entity result = accessor.QuerySingle<Entity>(commandText, CommandType.Text, ParametersVisitor.Empty);
            Assert.AreEqual(1, result.Id);
            Assert.IsNull(result.Name);
        });

        [TestMethod]
        public Task QuerySingle_PrimitiveResult_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT 1";
            bool result = accessor.QuerySingle<bool>(commandText, CommandType.Text, ParametersVisitor.Empty);
            Assert.IsTrue(result);
        });

        [TestMethod]
        [Ignore("https://github.com/DapperLib/Dapper/issues/1901")]
        public Task QuerySingle_PrimitiveResult_Async_Success() => ExecuteTest(async accessor =>
        {
            const string commandText = "SELECT 1";
            bool result = await accessor.QuerySingleAsync<bool>(commandText, CommandType.Text, ParametersVisitor.Empty, default).ConfigureAwait(false);
            Assert.IsTrue(result);
        });

        [TestMethod]
        public Task QuerySingle_WithPrimitiveParameter_UsingLambdaSyntax_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT @agentid AS [id], N'beef' AS [name]";
            ParametersVisitor parameters = accessor.Parameters().SetInt32("agentid", 6).Build();
            Entity result = accessor.QuerySingle<Entity>(commandText, CommandType.Text, parameters);
            Assert.AreEqual(6, result.Id);
            Assert.AreEqual("beef", result.Name);
            Assert.AreEqual(default, result.Price);
        });

        [TestMethod]
        public Task QuerySingle_WithPrimitiveParameter_UsingLambdaAndTemplateSyntax_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT @agentid AS [id], N'beef' AS [name]";
            ParametersVisitor parameters = accessor.Parameters().SetFromTemplate(new { agentid = 6 }).Build();
            Entity result = accessor.QuerySingle<Entity>(commandText, CommandType.Text, parameters);
            Assert.AreEqual(6, result.Id);
            Assert.AreEqual("beef", result.Name);
            Assert.AreEqual(default, result.Price);
        });

        [TestMethod]
        public Task QuerySingle_WithPrimitiveParameter_UsingVariableSyntax_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT @agentid AS [id], N'beef' AS [name]";
            ParametersVisitor @params = accessor.Parameters()
                                                .SetInt32("agentid", 6)
                                                .Build();
            Entity result = accessor.QuerySingle<Entity>(commandText, CommandType.Text, @params);
            Assert.AreEqual(6, result.Id);
            Assert.AreEqual("beef", result.Name);
            Assert.AreEqual(default, result.Price);
        });

        [TestMethod]
        public Task QuerySingle_WithPrimitiveParameter_UsingVariableAndTemplateSyntax_Success() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT @agentid AS [id], N'beef' AS [name], @direction AS [direction]";
            ParametersVisitor @params = accessor.Parameters()
                                                .SetFromTemplate(new
                                                {
                                                    agentid = 6, direction = (Direction?)Direction.Descending
                                                })
                                                .Build();
            Entity result = accessor.QuerySingle<Entity>(commandText, CommandType.Text, @params);
            Assert.AreEqual(6, result.Id);
            Assert.AreEqual("beef", result.Name);
            Assert.AreEqual(default, result.Price);
            Assert.AreEqual(Direction.Descending, result.Direction);
        });

        [TestMethod]
        public Task SetFromTemplate_WithEnumParameter_DbTypeIsResolvedFromEnumBaseType() => ExecuteTest(accessor =>
        {
            const string commandText = "SELECT SQL_VARIANT_PROPERTY(@direction, N'BaseType')";
            ParametersVisitor @params = accessor.Parameters()
                                                .SetFromTemplate(new
                                                {
                                                    direction = Direction.Descending
                                                })
                                                .Build();
            string baseType = accessor.QuerySingle<string>(commandText, CommandType.Text, @params);
            Assert.AreEqual("tinyint", baseType);
        });

        [TestMethod]
        public Task QueryMany_WithTableValueParameter_Success() => ExecuteTest(accessor =>
        {
            const string commandText = """
                                       SELECT [intvalue] AS [id], [stringvalue] AS [name]
                                       FROM @translations
                                       """;
            StructuredType_IntString translationsParam = new StructuredType_IntString
            {
                { 7, "de" },
                { 9, "en" }
            };

            ParametersVisitor parameters = accessor.Parameters().SetStructured("translations", translationsParam).Build();
            IList<Entity> result = accessor.QueryMany<Entity>(commandText, CommandType.Text, parameters).ToArray();
            Assert.HasCount(2, result);
            Assert.AreEqual(7, result[0].Id);
            Assert.AreEqual("de", result[0].Name);
            Assert.AreEqual(default, result[0].Price);
            Assert.AreEqual(9, result[1].Id);
            Assert.AreEqual("en", result[1].Name);
            Assert.AreEqual(default, result[1].Price);
        });

        [TestMethod]
        public Task QueryMultiple_UsingTemplate_Success() => ExecuteTest(accessor =>
        {
            const string commandText = """
                                       SELECT @agentid AS [id], N'beef' AS [name], [decimalvalue] AS [price]
                                       FROM @values
                                       SELECT [intvalue]
                                       FROM @ids
                                       """;

            StructuredType_IntStringDecimal valuesParam = new StructuredType_IntStringDecimal { { 5, "cake", 3.975M } };
            StructuredType_Int idsParam = StructuredType_Int.From(new[] { 1, 2 }, (x, y) => x.Add(y));

            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetFromTemplate(new
                                                   {
                                                       agentid = 6,
                                                       values = valuesParam,
                                                       ids = idsParam
                                                   })
                                                   .Build();
            using (IMultipleResultReader reader = accessor.QueryMultiple(commandText, CommandType.Text, parameters))
            {
                Entity entity = reader.ReadSingle<Entity>();
                IEnumerable<int> ids = reader.ReadMany<int>();

                Assert.AreEqual(6, entity.Id);
                Assert.AreEqual("beef", entity.Name);
                Assert.AreEqual(3.98M, entity.Price);
                AssertAreEqual(new[] { 1, 2 }, ids);
            }
        });

        [TestMethod]
        public Task QueryMultiple_UsingTypedMethod_Success() => ExecuteTest(accessor =>
        {
            const string commandText = """
                                       SELECT @agentid AS [id], N'beef' AS [name], [decimalvalue] AS [price]
                                       FROM @values
                                       SELECT [intvalue]
                                       FROM @ids
                                       """;

            StructuredType_IntStringDecimal valuesParam = new StructuredType_IntStringDecimal { { 5, "cake", 3.975M } };
            StructuredType_Int idsParam = StructuredType_Int.From(new[] { 1, 2 }, (x, y) => x.Add(y));

            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetInt32("agentid", 6)
                                                   .SetStructured("values", valuesParam)
                                                   .SetStructured("ids", idsParam)
                                                   .Build();
            using (IMultipleResultReader reader = accessor.QueryMultiple(commandText, CommandType.Text, parameters))
            {
                Entity entity = reader.ReadSingle<Entity>();
                IEnumerable<int> ids = reader.ReadMany<int>();

                Assert.AreEqual(6, entity.Id);
                Assert.AreEqual("beef", entity.Name);
                Assert.AreEqual(3.98M, entity.Price);
                AssertAreEqual(new[] { 1, 2 }, ids);
            }
        });

        [TestMethod]
        public Task CustomSqlMetadata_MaxLength_ValueTooLarge_ThrowsException() => ExecuteTest(accessor =>
        {
            IParameterBuilder parameterBuilder = accessor.Parameters();
            InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => parameterBuilder.SetStructured("values", new StructuredType_String_Custom { "abc" }));
            AssertEqual("""
                            The value at row 0 for column 'stringValue' has a length of 3 which exceeds the maximum length of the data type (1)
                            -
                            Value: abc
                            """, exception.Message, extension: "txt");
        });

        [TestMethod]
        public Task CustomSqlMetadata_Scale_DecimalValueIsRounded() => ExecuteTest(accessor =>
        {
            const string commandText = """
                                       SELECT [decimalvalue]
                                       FROM @values
                                       """;

            ParametersVisitor parameters = accessor.Parameters().SetStructured("values", new StructuredType_Decimal_Custom { 3.975M }).Build();
            decimal result = accessor.QuerySingle<decimal>(commandText, CommandType.Text, parameters);
            Assert.AreEqual(4M, result);
        });

        [TestMethod]
        public Task QueryFileAsync() => ExecuteTest(async accessor =>
        {
            FileEntity? file = null;
            try
            {
                file = await accessor.QueryFileAsync("SELECT [filename] = N'image.png', [data] = 0x2", CommandType.Text, ParametersVisitor.Empty, CancellationToken.None);
                Assert.AreEqual("image.png", file.FileName);
                Assert.IsNotNull(file.Data);
                Assert.AreEqual("Dibix.ReaderOwningStream", file.Data.GetType().FullName, "Unexpected stream type");
                using MemoryStream stream = new MemoryStream();
                await file.Data.CopyToAsync(stream).ConfigureAwait(false);
                byte[] data = stream.GetBuffer();
                Assert.HasCount(256, data);
                Assert.AreEqual((byte)2, data[0]);
            }
            finally
            {
                if (file != null)
                    await file.Data.DisposeAsync().ConfigureAwait(false);
            }
        });

        [TestMethod]
        public Task QueryFile_WithNoRows_ThrowsExceptionAndDoesNotBlockConnection_Issue_169() => ExecuteTest(async accessor =>
        {
            DatabaseAccessException singleException = Assert.ThrowsExactly<DatabaseAccessException>(() =>
            {
                const string commandText = """
                                           SELECT [filename] = NULL, [data] = NULL
                                           WHERE 1 = 2
                                           """;
                accessor.QueryFile(commandText, CommandType.Text, ParametersVisitor.Empty);
            });
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsNoElements, singleException.AdditionalErrorCode);
            FileEntity? file = null;
            try
            {
                file = accessor.QueryFile("SELECT [filename] = N'image.png', [data] = 0x2", CommandType.Text, ParametersVisitor.Empty);
                Assert.AreEqual("image.png", file.FileName);
                Assert.IsNotNull(file.Data);
                Assert.AreEqual("Dibix.ReaderOwningStream", file.Data.GetType().FullName, "Unexpected stream type");
                using MemoryStream stream = new MemoryStream();
                await file.Data.CopyToAsync(stream).ConfigureAwait(false);
                byte[] data = stream.GetBuffer();
                Assert.HasCount(256, data);
                Assert.AreEqual((byte)2, data[0]);
            }
            finally
            {
                if (file != null)
                    await file.Data.DisposeAsync().ConfigureAwait(false);
            }
        });

        [TestMethod]
        public Task QueryFile_WithSqlError_ThrowsDatabaseAccessException_Issue_169() => ExecuteTest(accessor =>
        {
            DatabaseAccessException singleException = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QueryFile("THROW 404001, N'Not Found', 1", CommandType.Text, ParametersVisitor.Empty));
            Assert.AreEqual(404001, singleException.SqlErrorNumber);
            Assert.AreEqual(DatabaseAccessErrorCode.None, singleException.AdditionalErrorCode);
            AssertEqual("""
                            Not Found
                            CommandType: Text
                            CommandText: <Inline>
                            """, singleException.Message, extension: "txt");
        });

        [TestMethod]
        public Task QueryFileAsync_WithSqlError_ThrowsDatabaseAccessException_Issue_169() => ExecuteTest(async accessor =>
        {
            DatabaseAccessException singleException = await Assert.ThrowsExactlyAsync<DatabaseAccessException>(() => accessor.QueryFileAsync("THROW 404001, N'Not Found', 1", CommandType.Text, ParametersVisitor.Empty, CancellationToken.None));
            Assert.AreEqual(404001, singleException.SqlErrorNumber);
            Assert.AreEqual(DatabaseAccessErrorCode.None, singleException.AdditionalErrorCode);
            AssertEqual("""
                            Not Found
                            CommandType: Text
                            CommandText: <Inline>
                            """, singleException.Message, extension: "txt");
        });

        [TestMethod]
        public Task QueryFileAsync_WithParameters_ParametersAreApplied_Issue_169() => ExecuteTest(async accessor =>
        {
            FileEntity? file = null;
            try
            {
                const string commandText = """
                                           SELECT [filename] = N'image.png', [data] = 0x2
                                           WHERE @id = 1
                                           """;
                ParametersVisitor parameters = accessor.Parameters()
                                                       .SetInt32("id", 1)
                                                       .Build();
                file = await accessor.QueryFileAsync(commandText, CommandType.Text, parameters, CancellationToken.None);
                Assert.AreEqual("image.png", file.FileName);
                Assert.IsNotNull(file.Data);
                Assert.AreEqual("Dibix.ReaderOwningStream", file.Data.GetType().FullName, "Unexpected stream type");
                using MemoryStream stream = new MemoryStream();
                await file.Data.CopyToAsync(stream).ConfigureAwait(false);
                byte[] data = stream.GetBuffer();
                Assert.HasCount(256, data);
                Assert.AreEqual((byte)2, data[0]);
            }
            finally
            {
                if (file != null)
                    await file.Data.DisposeAsync().ConfigureAwait(false);
            }
        });

        [TestMethod]
        public Task QueryFileAsync_WithStoredProcedure_CommandTypeIsApplied_Issue_169() => ExecuteTest(async accessor =>
        {
            const string commandText = "[dbo].[_dibix_tests_file]";
            ParametersVisitor parameters = accessor.Parameters()
                                                   .SetString("filename", "image.png")
                                                   .Build();

            FileEntity? file = null;
            try
            {
                file = await accessor.QueryFileAsync(commandText, CommandType.StoredProcedure, parameters, CancellationToken.None);
                Assert.AreEqual("image.png", file.FileName);
                Assert.IsNotNull(file.Data);
                Assert.AreEqual("Dibix.ReaderOwningStream", file.Data.GetType().FullName, "Unexpected stream type");
                using MemoryStream stream = new MemoryStream();
                await file.Data.CopyToAsync(stream).ConfigureAwait(false);
                byte[] data = stream.GetBuffer();
                Assert.HasCount(256, data);
                Assert.AreEqual((byte)2, data[0]);
            }
            finally
            {
                if (file != null)
                    await file.Data.DisposeAsync().ConfigureAwait(false);
            }
        });

        private sealed class UnformattableValue
        {
            public override string ToString() => throw new NotSupportedException("Not formattable");
        }
    }
}