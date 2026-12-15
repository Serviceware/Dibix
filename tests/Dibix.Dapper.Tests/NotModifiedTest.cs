using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Dibix.Dapper.Tests
{
    [TestClass]
    public sealed class NotModifiedTest : DapperTestBase
    {
        private const string ETag = "2af35be0";

        // Mirrors the recommended pattern: The marker is assigned in all code paths and the result is skipped using a bare RETURN
        private const string CommandText = $"""
                                            SET @notmodified = IIF(@ifnonematch = N'{ETag}', N'{ETag}', NULL)

                                            IF @notmodified IS NOT NULL
                                                RETURN

                                            SELECT [x].[name], [y].[name]
                                            FROM (VALUES (N'feature1')) AS [x]([name])
                                            INNER JOIN (VALUES (N'black', N'feature1')) AS [y]([name], [name_feature]) ON [x].[name] = [y].[name_feature]
                                            WHERE @empty = 0
                                            """;
        // Root row plus a child collection, as generated for '@Return ... Name:Items' + '@MergeGridResult'
        private const string MultipleResultCommandText = $"""
                                                          SET @notmodified = IIF(@ifnonematch = N'{ETag}', N'{ETag}', NULL)

                                                          IF @notmodified IS NOT NULL
                                                              RETURN

                                                          SELECT [name] = N'feature1' WHERE @empty = 0
                                                          SELECT [name] = N'black'
                                                          """;
        private const string SplitOn = "name";
        private static readonly Type[] MultiMapTypes = [typeof(FeatureEntity), typeof(FeatureItemEntity)];

        [TestMethod]
        public Task QuerySingle_WithNotModified_SkipsCardinalityCheck() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, ETag, empty: false, out IOutParameter<string> notModified);
            FeatureEntity result = accessor.QuerySingle<FeatureEntity>(CommandText, CommandType.Text, parameters, MultiMapTypes, SplitOn);
            Assert.IsNull(result);
            Assert.AreEqual(ETag, notModified.Result);
        });

        [TestMethod]
        public Task QuerySingleAsync_WithNotModified_SkipsCardinalityCheck() => ExecuteTest(async accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, ETag, empty: false, out IOutParameter<string> notModified);
            FeatureEntity result = await accessor.QuerySingleAsync<FeatureEntity>(CommandText, CommandType.Text, parameters, MultiMapTypes, SplitOn, default).ConfigureAwait(false);
            Assert.IsNull(result);
            Assert.AreEqual(ETag, notModified.Result);
        });

        [TestMethod]
        public Task QuerySingleAsync_WithoutMultiMap_WithNotModified_SkipsCardinalityCheck() => ExecuteTest(async accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, ETag, empty: false, out IOutParameter<string> notModified);
            string? result = await accessor.QuerySingleAsync<string>(CommandText, CommandType.Text, parameters, default).ConfigureAwait(false);
            Assert.IsNull(result);
            Assert.AreEqual(ETag, notModified.Result);
        });

        [TestMethod]
        public Task QuerySingleOrDefault_WithNotModified_SkipsCardinalityCheck() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, ETag, empty: false, out IOutParameter<string> notModified);
            FeatureEntity? result = accessor.QuerySingleOrDefault<FeatureEntity>(CommandText, CommandType.Text, parameters, MultiMapTypes, SplitOn);
            Assert.IsNull(result);
            Assert.AreEqual(ETag, notModified.Result);
        });

        [TestMethod]
        public Task QuerySingle_WithStaleETag_ReturnsResult() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, "9c1d7e42", empty: false, out IOutParameter<string> notModified);
            FeatureEntity result = accessor.QuerySingle<FeatureEntity>(CommandText, CommandType.Text, parameters, MultiMapTypes, SplitOn);
            Assert.AreEqual("feature1", result.Name);
            Assert.HasCount(1, result.Items);
            Assert.IsNull(notModified.Result);
        });

        [TestMethod]
        public Task QuerySingle_WithStaleETag_AndNoRows_ThrowsException() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, "9c1d7e42", empty: true, out _);
            DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(() => accessor.QuerySingle<FeatureEntity>(CommandText, CommandType.Text, parameters, MultiMapTypes, SplitOn));
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsNoElements, exception.AdditionalErrorCode);
        });

        [TestMethod]
        public Task QuerySingleOrDefault_WithStaleETag_AndNoRows_ReturnsNull() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, "9c1d7e42", empty: true, out IOutParameter<string> notModified);
            FeatureEntity? result = accessor.QuerySingleOrDefault<FeatureEntity>(CommandText, CommandType.Text, parameters, MultiMapTypes, SplitOn);
            Assert.IsNull(result);
            Assert.IsNull(notModified.Result);
        });

        [TestMethod]
        public Task QueryMultiple_WithNotModified_ReturnsNotModified() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, ETag, empty: false, out IOutParameter<string> notModified);
            using IMultipleResultReader reader = accessor.QueryMultiple(MultipleResultCommandText, CommandType.Text, parameters);
            Assert.IsTrue(reader.IsConsumed); // No result set on the Not Modified path, so the accessor must not read
            Assert.AreEqual(ETag, notModified.Result);
        });

        [TestMethod]
        public Task QueryMultipleAsync_WithNotModified_ReturnsNotModified() => ExecuteTest(async accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, ETag, empty: false, out IOutParameter<string> notModified);
            using IMultipleResultReader reader = await accessor.QueryMultipleAsync(MultipleResultCommandText, CommandType.Text, parameters, default).ConfigureAwait(false);
            Assert.IsTrue(reader.IsConsumed);
            Assert.AreEqual(ETag, notModified.Result);
        });

        [TestMethod]
        public Task QueryMultiple_WithStaleETag_ReadsAllResults() => ExecuteTest(accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, "9c1d7e42", empty: false, out IOutParameter<string> notModified);
            using IMultipleResultReader reader = accessor.QueryMultiple(MultipleResultCommandText, CommandType.Text, parameters);
            Assert.IsFalse(reader.IsConsumed);
            FeatureEntity result = reader.ReadSingle<FeatureEntity>();
            result.Items.ReplaceWith(reader.ReadMany<FeatureItemEntity>());
            Assert.AreEqual("feature1", result.Name);
            Assert.HasCount(1, result.Items);
            Assert.IsTrue(reader.IsConsumed);
            Assert.IsNull(notModified.Result);
        });

        [TestMethod]
        public Task QueryMultipleAsync_WithStaleETag_ReadsAllResults() => ExecuteTest(async accessor =>
        {
            ParametersVisitor parameters = BuildParameters(accessor, "9c1d7e42", empty: false, out IOutParameter<string> notModified);
            using IMultipleResultReader reader = await accessor.QueryMultipleAsync(MultipleResultCommandText, CommandType.Text, parameters, default).ConfigureAwait(false);
            Assert.IsFalse(reader.IsConsumed);
            FeatureEntity result = await reader.ReadSingleAsync<FeatureEntity>().ConfigureAwait(false);
            result.Items.ReplaceWith(await reader.ReadManyAsync<FeatureItemEntity>().ConfigureAwait(false));
            Assert.AreEqual("feature1", result.Name);
            Assert.HasCount(1, result.Items);
            Assert.IsTrue(reader.IsConsumed);
            Assert.IsNull(notModified.Result);
        });

        private static ParametersVisitor BuildParameters(IDatabaseAccessor accessor, string ifNoneMatch, bool empty, out IOutParameter<string> notModified)
        {
            return accessor.Parameters()
                           .SetString("ifnonematch", ifNoneMatch)
                           .SetBoolean("empty", empty)
                           .SetNotModified("notmodified", out notModified)
                           .Build();
        }

        private sealed class FeatureEntity
        {
            [Key]
            public string? Name { get; set; }
            public IList<FeatureItemEntity> Items { get; } = new Collection<FeatureItemEntity>();
        }

        private sealed class FeatureItemEntity
        {
            [Key]
            public string? Name { get; set; }
        }
    }
}