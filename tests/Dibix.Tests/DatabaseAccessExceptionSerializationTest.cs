#if NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Formatters.Binary;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Dibix.Tests
{
    [TestClass]
    public sealed class DatabaseAccessExceptionSerializationTest
    {
        [TestMethod]
        public void IsSerializable() => Assert.IsTrue(typeof(DatabaseAccessException).IsSerializable);

        [TestMethod]
        public void RoundTrip_SqlException()
        {
            DatabaseAccessException expected = Remote.CatchSqlError();
            DatabaseAccessException actual = RoundTrip(expected);

            AssertEqual(expected, actual);
            SqlException expectedInner = (SqlException)expected.InnerException;
            Assert.IsInstanceOfType<SqlException>(actual.InnerException);
            SqlException actualInner = (SqlException)actual.InnerException;
            Assert.IsNotNull(actual.SqlErrorNumber);
            Assert.AreEqual(expectedInner.Number, actual.SqlErrorNumber);
            Assert.AreEqual(expectedInner.Number, actualInner.Number);
            Assert.AreEqual(expectedInner.Class, actualInner.Class);
            Assert.AreEqual(expectedInner.State, actualInner.State);
            Assert.HasCount(expectedInner.Errors.Count, actualInner.Errors);
        }

        [TestMethod]
        public void RoundTrip_TruncatedParameters_AreKept()
        {
            DatabaseAccessException actual = RoundTrip(Remote.CatchSqlError());

            // The public properties contain the full value, while ToString() uses the truncated one
            string longValue = new string('x', Remote.LongValueLength);
            Assert.Contains(longValue, actual.ParameterDump);
            Assert.Contains(longValue, actual.TSqlDebugStatement);
            Assert.DoesNotContain(longValue, actual.ToString());
            Assert.Contains("<TRUNCATED>", actual.ToString());
        }

        [TestMethod]
        public void RoundTrip_WithoutInnerException()
        {
            DatabaseAccessException expected = Assert.ThrowsExactly<DatabaseAccessException>(() =>
            {
                using IDatabaseAccessor accessor = new TestDatabaseAccessor(error: null);
                accessor.QuerySingle<int>("SELECT 1 WHERE 1 = 2", CommandType.Text, ParametersVisitor.Empty);
            });
            DatabaseAccessException actual = RoundTrip(expected);

            AssertEqual(expected, actual);
            Assert.AreEqual(DatabaseAccessErrorCode.SequenceContainsNoElements, actual.AdditionalErrorCode);
            Assert.IsNull(actual.SqlErrorNumber);
            Assert.IsNull(actual.InnerException);
        }

        [TestMethod]
        public void RoundTrip_NestedInnerExceptionsAndData()
        {
            DatabaseAccessException expected = Remote.Catch(new DataException("Error parsing column 0", new InvalidCastException("Invalid cast")));
            expected.Data["key"] = 42;
            Exception actual = RoundTrip<Exception>(new InvalidOperationException("Outer", expected));

            Assert.IsInstanceOfType<DatabaseAccessException>(actual.InnerException);
            DatabaseAccessException actualInner = (DatabaseAccessException)actual.InnerException;
            AssertEqual(expected, actualInner);
            Assert.AreEqual(42, actualInner.Data["key"]);
            Assert.IsInstanceOfType<DataException>(actualInner.InnerException);
            Assert.IsInstanceOfType<InvalidCastException>(actualInner.InnerException.InnerException);
        }

        [TestMethod]
        public void ThrownInOtherAppDomain_IsReceivedByCaller()
        {
            AppDomain domain = AppDomain.CreateDomain("other", null, AppDomain.CurrentDomain.SetupInformation);
            try
            {
                Remote remote = (Remote)domain.CreateInstanceAndUnwrap(typeof(Remote).Assembly.FullName, typeof(Remote).FullName);
                DatabaseAccessException exception = Assert.ThrowsExactly<DatabaseAccessException>(remote.ThrowSqlError);

                Assert.IsInstanceOfType<SqlException>(exception.InnerException);
                Assert.IsNotNull(exception.SqlErrorNumber);
                Assert.AreEqual(((SqlException)exception.InnerException).Number, exception.SqlErrorNumber);
                Assert.AreEqual(Remote.CommandText, exception.CommandText);
                Assert.IsFalse(String.IsNullOrEmpty(exception.ParameterDump));
                Assert.IsFalse(String.IsNullOrEmpty(exception.TSqlDebugStatement));
                Assert.IsNull(exception.Parameters);
            }
            finally
            {
                AppDomain.Unload(domain);
            }
        }

        private static void AssertEqual(DatabaseAccessException expected, DatabaseAccessException actual)
        {
            Assert.AreEqual(expected.Message, actual.Message);
            Assert.AreEqual(expected.HResult, actual.HResult);
            Assert.AreEqual(expected.Source, actual.Source);
            Assert.AreEqual(expected.StackTrace, actual.StackTrace);
            Assert.AreEqual(expected.CommandType, actual.CommandType);
            Assert.AreEqual(expected.CommandText, actual.CommandText);
            Assert.AreEqual(expected.ParameterDump, actual.ParameterDump);
            Assert.AreEqual(expected.TSqlDebugStatement, actual.TSqlDebugStatement);
            Assert.AreEqual(expected.AdditionalErrorCode, actual.AdditionalErrorCode);
            Assert.AreEqual(expected.SqlErrorNumber, actual.SqlErrorNumber);
            Assert.IsNotNull(expected.Parameters);
            Assert.IsNull(actual.Parameters);
        }

        private static T RoundTrip<T>(T exception) where T : Exception
        {
            using MemoryStream stream = new MemoryStream();
            BinaryFormatter formatter = new BinaryFormatter();
            formatter.Serialize(stream, exception);
            stream.Position = 0;
            return (T)formatter.Deserialize(stream);
        }

        private sealed class Remote : MarshalByRefObject
        {
            public const string CommandText = "[dbo].[test]";
            public const int LongValueLength = 1001; // SqlDiagnosticsUtility.MaxParameterValueLength + 1

            public void ThrowSqlError() => Throw(CreateSqlException());

            public static DatabaseAccessException CatchSqlError() => Catch(CreateSqlException());

            public static DatabaseAccessException Catch(Exception error) => Assert.ThrowsExactly<DatabaseAccessException>(() => Throw(error));

            private static void Throw(Exception error)
            {
                using IDatabaseAccessor accessor = new TestDatabaseAccessor(error);
                ParametersVisitor parameters = accessor.Parameters()
                                                       .SetString("text", new string('x', LongValueLength))
                                                       .SetBytes("binary", new byte[] { 1, 2 })
                                                       .SetStructured("ids", new IdSet { 1, 2 })
                                                       .Build();
                accessor.Execute(CommandText, CommandType.StoredProcedure, parameters);
            }

            // SqlException cannot be constructed, but failing to connect produces a genuine one without requiring a server
            // Without pooling, because tests running in parallel would otherwise wait for each other and get a pool timeout instead
            private static SqlException CreateSqlException()
            {
                using SqlConnection connection = new SqlConnection("Data Source=tcp:127.0.0.1,1;Connect Timeout=5;Pooling=false;Integrated Security=true");
                return Assert.ThrowsExactly<SqlException>(connection.Open);
            }
        }

        private sealed class IdSet : StructuredType<IdSet>
        {
            public override string TypeName => "[dbo].[idset]";

            public void Add(int id) => AddRecord(id);

            protected override void CollectMetadata(ISqlMetadataCollector collector) => collector.RegisterMetadata("id", SqlDbType.Int);
        }

        private sealed class TestDatabaseAccessor : DatabaseAccessor
        {
            private readonly Exception _error;

            public TestDatabaseAccessor(Exception error) : base(new SqlConnection(), new DatabaseAccessorOptions()) => _error = error;

            protected override int Execute(string commandText, CommandType commandType, ParametersVisitor parameters) => throw _error;

            protected override IEnumerable<T> QueryMany<T>(string commandText, CommandType commandType, ParametersVisitor parameters) => Enumerable.Empty<T>();

            protected override Task<int> ExecuteAsync(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken) => throw new NotSupportedException();
            protected override Task<IEnumerable<T>> QueryManyAsync<T>(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken) => throw new NotSupportedException();
            protected override IEnumerable<TReturn> QueryMany<TReturn>(string commandText, CommandType commandType, ParametersVisitor parameters, Type[] types, Func<object[], TReturn> map, string splitOn) => throw new NotSupportedException();
            protected override Task<IEnumerable<TReturn>> QueryManyAsync<TReturn>(string commandText, CommandType commandType, ParametersVisitor parameters, Type[] types, Func<object[], TReturn> map, string splitOn, CancellationToken cancellationToken) => throw new NotSupportedException();
            protected override IMultipleResultReader QueryMultiple(string commandText, CommandType commandType, ParametersVisitor parameters) => throw new NotSupportedException();
            protected override Task<IMultipleResultReader> QueryMultipleAsync(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken) => throw new NotSupportedException();
            protected override IEnumerable<TReturn> Parse<TReturn>(IDataReader reader) => throw new NotSupportedException();
        }
    }
}
#endif