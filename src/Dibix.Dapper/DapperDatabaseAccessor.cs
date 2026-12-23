using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;

namespace Dibix.Dapper
{
    public class DapperDatabaseAccessor : DatabaseAccessor, IDatabaseAccessor, IDisposable
    {
        #region Fields
        // We would like to change the default to false, but we cannot guarantee,
        // that consumers already extend the lifetime of their connection scope,
        // which is required in this case.
        private const bool BufferResults = true;
        #endregion

        #region Constructor
        public DapperDatabaseAccessor(DbConnection connection, DatabaseAccessorOptions options) : base(connection, options)
        {
        }

        static DapperDatabaseAccessor()
        {
            ConfigureDapper();
        }
        #endregion

        #region Overrides
        protected override int Execute(string commandText, CommandType commandType, ParametersVisitor parameters)
        {
            CommandDefinition command = PrepareCommand(commandText, commandType, parameters);
            return Connection.Execute(command);
        }

        protected override Task<int> ExecuteAsync(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken)
        {
            CommandDefinition command = PrepareCommand(commandText, commandType, parameters, cancellationToken: cancellationToken);
            return Connection.ExecuteAsync(command);
        }

        protected override IEnumerable<T> QueryMany<T>(string commandText, CommandType commandType, ParametersVisitor parameters)
        {
            DecoratedTypeMap.Adapt<T>();
            DynamicParametersWrapper @params = CreateParameters(parameters);
            CommandDefinition command = PrepareCommand(commandText, commandType, @params);
            IEnumerable<T> result = Connection.Query<T>(command);
            CompleteOutputParameters(command, @params);
            return result;
        }

        protected override async Task<IEnumerable<T>> QueryManyAsync<T>(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken)
        {
            DecoratedTypeMap.Adapt<T>();
            DynamicParametersWrapper @params = CreateParameters(parameters);
            CommandDefinition command = PrepareCommand(commandText, commandType, @params, cancellationToken);
            IEnumerable<T> result = await Connection.QueryAsync<T>(command).ConfigureAwait(false);
            CompleteOutputParameters(command, @params);
            return result;
        }

        protected override IEnumerable<TReturn> QueryMany<TReturn>(string commandText, CommandType commandType, ParametersVisitor parameters, Type[] types, Func<object[], TReturn> map, string splitOn)
        {
            DecoratedTypeMap.Adapt(types);
            DynamicParametersWrapper @params = CreateParameters(parameters);

            if (parameters.HasNotModifiedParameter)
                return QueryManyWithOptionalResultSet(commandText, commandType, @params, types, map, splitOn);

            return Connection.Query(commandText, types, map, @params, Options.DefaultTransaction, CollectBufferResultsValue(), splitOn, Options.DefaultCommandTimeout, commandType);
        }

        protected override async Task<IEnumerable<TReturn>> QueryManyAsync<TReturn>(string commandText, CommandType commandType, ParametersVisitor parameters, Type[] types, Func<object[], TReturn> map, string splitOn, CancellationToken cancellationToken)
        {
            DecoratedTypeMap.Adapt(types);
            // NOTE: Apparently there is no overload in Dapper that either accepts CancellationToken or CommandDefinition and Type[]
            DynamicParametersWrapper @params = CreateParameters(parameters);

            if (parameters.HasNotModifiedParameter)
                return await QueryManyWithOptionalResultSetAsync(commandText, commandType, @params, types, map, splitOn, cancellationToken).ConfigureAwait(false);

            return await Connection.QueryAsync(commandText, types, map, @params, Options.DefaultTransaction, CollectBufferResultsValue(), splitOn, Options.DefaultCommandTimeout, commandType).ConfigureAwait(false);
        }

        protected override IMultipleResultReader QueryMultiple(string commandText, CommandType commandType, ParametersVisitor parameters)
        {
            DynamicParametersWrapper @params = CreateParameters(parameters);
            CommandDefinition commandDefinition = PrepareCommand(commandText, commandType, @params);
            SqlMapper.GridReader reader;

            if (parameters.HasNotModifiedParameter)
                reader = CreateGridReaderWithOptionalResultSet(Connection.ExecuteReader(commandDefinition, CommandBehavior.SequentialAccess), @params, default);
            else
                reader = Connection.QueryMultiple(commandDefinition);

            return new DapperGridResultReader(reader, commandText, commandType, parameters, DbProviderAdapter, Options, CancellationToken.None);
        }

        protected override async Task<IMultipleResultReader> QueryMultipleAsync(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken)
        {
            DynamicParametersWrapper @params = CreateParameters(parameters);
            CommandDefinition commandDefinition = PrepareCommand(commandText, commandType, @params, cancellationToken);
            SqlMapper.GridReader reader;

            if (parameters.HasNotModifiedParameter)
                reader = CreateGridReaderWithOptionalResultSet(await Connection.ExecuteReaderAsync(commandDefinition, CommandBehavior.SequentialAccess).ConfigureAwait(false), @params, cancellationToken);
            else
                reader = await Connection.QueryMultipleAsync(commandDefinition).ConfigureAwait(false);

            return new DapperGridResultReader(reader, commandText, commandType, parameters, DbProviderAdapter, Options, cancellationToken);
        }

        protected override IEnumerable<TReturn> Parse<TReturn>(IDataReader reader) => reader.Parse<TReturn>();

        protected CommandDefinition PrepareCommand(string commandText, CommandType commandType, ParametersVisitor parameters, CancellationToken cancellationToken = default) => PrepareCommand(commandText, commandType, CreateParameters(parameters), cancellationToken);

        protected override void DisposeConnection()
        {
            if (Options.OnDispose != null)
                Options.OnDispose.Invoke();
            else
                base.DisposeConnection();
        }
        #endregion

        #region Protected Methods
        protected object CollectParameters(ParametersVisitor parametersVisitor) => CreateParameters(parametersVisitor);
        #endregion

        #region Private Methods
        private CommandDefinition PrepareCommand(string commandText, CommandType commandType, DynamicParametersWrapper @params, CancellationToken cancellationToken = default)
        {
            CommandFlags flags = CollectCommandFlags();
            CommandDefinition commandDefinition = new CommandDefinition(commandText, @params, Options.DefaultTransaction, Options.DefaultCommandTimeout, commandType, flags, cancellationToken: cancellationToken);
            return commandDefinition;
        }

        private DynamicParametersWrapper CreateParameters(ParametersVisitor parametersVisitor)
        {
            Guard.IsNotNull(parametersVisitor, nameof(parametersVisitor));
            DynamicParameters @params = new DynamicParameters();
            DapperParameterCollector parameterCollector = new DapperParameterCollector(@params, DbProviderAdapter);
            parametersVisitor.VisitInputParameters(parameterCollector.VisitInputParameter);
            return new DynamicParametersWrapper(@params, parametersVisitor);
        }

        private CommandFlags CollectCommandFlags()
        {
            CommandFlags flags = CollectBufferResultsValue() ? CommandFlags.Buffered : CommandFlags.None;
            return flags;
        }

        private bool CollectBufferResultsValue() => Options.BufferResult ?? BufferResults;

        // Dapper does not read back output parameters, if the statement returns no result set (https://github.com/DapperLib/Dapper/issues/1244).
        // This happens, if a statement reports 'Not Modified' via its '/* @NotModified */' output parameter and skips the result using RETURN.
        // Fixed by https://github.com/DapperLib/Dapper/pull/2277, which is not released yet. Remove this, once it is (https://github.com/Serviceware/Dibix/issues/254).
        private static void CompleteOutputParameters(CommandDefinition command, DynamicParametersWrapper @params)
        {
            if (command.Buffered)
                @params.EnsureCompleted();
        }

        // Dapper's multi-map throws 'No columns were selected', if the statement returns no result set (https://github.com/DapperLib/Dapper/issues/1483).
        // A statement with a '/* @NotModified */' output parameter skips its result using RETURN, if the client's representation is still current.
        // Therefore, the reader is inspected first and the rows are only multi-mapped, if a result set exists.
        private IEnumerable<TReturn> QueryManyWithOptionalResultSet<TReturn>(string commandText, CommandType commandType, DynamicParametersWrapper @params, Type[] types, Func<object[], TReturn> map, string splitOn)
        {
            ICollection<TReturn> result = new List<TReturn>();
            CommandDefinition command = PrepareCommand(commandText, commandType, @params);
            using (IDataReader reader = Connection.ExecuteReader(command))
            {
                if (reader.FieldCount > 0)
                {
                    Func<IDataReader, object>[] rowParsers = CreateRowParsers(reader, types, splitOn);
                    while (reader.Read())
                    {
                        object[] row = ParseRow(reader, rowParsers);
                        result.Add(map(row));
                    }

                    while (reader.NextResult()) { }
                }
            }

            // Output parameters are populated, after the reader is closed
            @params.EnsureCompleted();
            return result;
        }

        private async Task<IEnumerable<TReturn>> QueryManyWithOptionalResultSetAsync<TReturn>(string commandText, CommandType commandType, DynamicParametersWrapper @params, Type[] types, Func<object[], TReturn> map, string splitOn, CancellationToken cancellationToken)
        {
            ICollection<TReturn> result = new List<TReturn>();
            CommandDefinition command = PrepareCommand(commandText, commandType, @params, cancellationToken);
            using (DbDataReader reader = await Connection.ExecuteReaderAsync(command).ConfigureAwait(false))
            {
                if (reader.FieldCount > 0)
                {
                    Func<IDataReader, object>[] rowParsers = CreateRowParsers(reader, types, splitOn);
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        object[] row = ParseRow(reader, rowParsers);
                        result.Add(map(row));
                    }

                    while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)) { }
                }
            }

            // Output parameters are populated, after the reader is closed
            @params.EnsureCompleted();
            return result;
        }

        // Dapper's grid reader throws 'No columns were selected' on the first read, if the statement returns no result set (https://github.com/DapperLib/Dapper/issues/1483),
        // and it only reads back output parameters, after all result sets are consumed.
        // A statement with a '/* @NotModified */' output parameter skips its results using RETURN, if the client's representation is still current.
        // Therefore, the reader is inspected first. If no result set exists, it is closed right away to read back the output parameters and no grid reader is returned.
        private static SqlMapper.GridReader CreateGridReaderWithOptionalResultSet(IDataReader reader, DynamicParametersWrapper @params, CancellationToken cancellationToken)
        {
            if (reader.FieldCount == 0)
            {
                reader.Dispose();

                // Output parameters are populated, after the reader is closed
                @params.EnsureCompleted();
                return null;
            }

            // Dapper's ExecuteReader wraps the data reader together with its command, which the grid reader requires
            if (reader is IWrappedDataReader { Command: { } command, Reader: DbDataReader dataReader })
                return new OptionalResultSetGridReader(command, dataReader, @params, cancellationToken);

            reader.Dispose();
            throw new InvalidOperationException($"Unexpected reader returned by Dapper's ExecuteReader: {reader.GetType()}");
        }

        // Port of Dapper's SqlMapper.GenerateDeserializers for typed multi-map segments:
        // The columns are split from right to left at the last column matching the respective splitOn name.
        private static Func<IDataReader, object>[] CreateRowParsers(IDataReader reader, Type[] types, string splitOn)
        {
            string[] splitOnNames = splitOn.Split(',').Select(x => x.Trim()).ToArray();
            int splitOnIndex = splitOnNames.Length - 1;
            int endIndex = reader.FieldCount;
            Func<IDataReader, object>[] rowParsers = new Func<IDataReader, object>[types.Length];

            for (int i = types.Length - 1; i >= 0; i--)
            {
                int startIndex = 0;
                if (i > 0)
                {
                    startIndex = GetNextSplit(reader, endIndex, splitOnNames[splitOnIndex]);
                    if (splitOnIndex > 0)
                        splitOnIndex--;
                }

                rowParsers[i] = reader.GetRowParser(types[i], startIndex, endIndex - startIndex, returnNullIfFirstMissing: i > 0);
                endIndex = startIndex;
            }

            return rowParsers;
        }

        // Port of Dapper's SqlMapper.GetNextSplit
        private static int GetNextSplit(IDataReader reader, int startIndex, string splitOn)
        {
            if (splitOn == "*")
                return startIndex - 1;

            for (int i = startIndex - 1; i > 0; i--)
            {
                if (String.Equals(splitOn, reader.GetName(i), StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            throw new ArgumentException($"Multi-map error: splitOn column '{splitOn}' was not found - please ensure your splitOn parameter is set and in the correct order", nameof(splitOn));
        }

        private static object[] ParseRow(IDataReader reader, IReadOnlyList<Func<IDataReader, object>> rowParsers)
        {
            object[] row = new object[rowParsers.Count];
            for (int i = 0; i < rowParsers.Count; i++)
                row[i] = rowParsers[i](reader);

            return row;
        }

        private static void ConfigureDapper()
        {
            SqlMapper.AddTypeHandler(new DapperUriTypeHandler());
            DecoratedTypeMap.RegisterOnce(FileEntityTypeMap.Type, (x, _) => new FileEntityTypeMap(x));
        }
        #endregion

        #region Nested Types
        private sealed class DynamicParametersWrapper : SqlMapper.IDynamicParameters, SqlMapper.IParameterLookup, SqlMapper.IParameterCallbacks
        {
            private readonly DynamicParameters _impl;
            private readonly SqlMapper.IDynamicParameters _dynamicParameters;
            private readonly SqlMapper.IParameterLookup _parameterLookup;
            private readonly SqlMapper.IParameterCallbacks _parameterCallbacks;
            private readonly ParametersVisitor _parametersVisitor;
            private bool _isCompleted;

            object SqlMapper.IParameterLookup.this[string name] => _parameterLookup[name];

            public DynamicParametersWrapper(DynamicParameters impl, ParametersVisitor parametersVisitor)
            {
                _impl = impl;
                _dynamicParameters = impl;
                _parameterLookup = impl;
                _parameterCallbacks = impl;
                _parametersVisitor = parametersVisitor;
            }

            void SqlMapper.IDynamicParameters.AddParameters(IDbCommand command, SqlMapper.Identity identity) => _dynamicParameters.AddParameters(command, identity);

            void SqlMapper.IParameterCallbacks.OnCompleted() => EnsureCompleted();

            public void EnsureCompleted()
            {
                if (_isCompleted)
                    return;

                _parametersVisitor.VisitOutputParameters(_impl.Get<object>);
                _parameterCallbacks.OnCompleted();
                _isCompleted = true;
            }
        }

        // Same as the grid reader returned by Dapper's QueryMultiple, but created from a reader, that was already inspected for a result set
        private sealed class OptionalResultSetGridReader : SqlMapper.GridReader
        {
            public OptionalResultSetGridReader(IDbCommand command, DbDataReader reader, DynamicParametersWrapper @params, CancellationToken cancellationToken) : base(command, reader, identity: null, onCompleted: _ => @params.EnsureCompleted(), cancellationToken: cancellationToken) { }
        }

        private sealed class DapperParameterCollector : DbParameterCollector
        {
            private readonly DynamicParameters _dynamicParameters;

            public DapperParameterCollector(DynamicParameters dynamicParameters, DbProviderAdapter dbProviderAdapter) : base(dbProviderAdapter)
            {
                _dynamicParameters = dynamicParameters;
            }

            public override void VisitInputParameter(string name, DbType dataType, object value, int? size, bool isOutput, CustomInputType customInputType)
            {
                object normalizedValue = NormalizeParameterValue(value);
                DbType? dbType = NormalizeParameterDbType(dataType, customInputType);
                ParameterDirection? direction = isOutput ? ParameterDirection.Output : null;
                int? normalizedSize = NormalizeParameterSize(size, dbType, isOutput);
                _dynamicParameters.Add(name, value: normalizedValue, dbType, direction, normalizedSize);
            }

            private object NormalizeParameterValue(object value)
            {
                if (value is StructuredType udt)
                    return new DapperStructuredTypeParameter(udt, DbProviderAdapter);

                return value;
            }

            private static DbType? NormalizeParameterDbType(DbType dbType, CustomInputType customInputType)
            {
                if (dbType == DbType.Xml)
                    return null; // You would guess DbType.Xml, but since Dapper treats .NET XML types (i.E. XElement) as custom types, DbType = null is expected

                if (customInputType != default)
                    return null; // Same weird logic like above. Dapper will only resolve the custom type handler, if the db type is null.

                return dbType;
            }

        }
        #endregion
    }
}