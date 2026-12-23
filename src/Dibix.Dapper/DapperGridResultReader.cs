using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;

namespace Dibix.Dapper
{
    internal sealed class DapperGridResultReader : MultipleResultReader, IMultipleResultReader, IDisposable
    {
        #region Fields
        // Null, if the statement returned no result set, i.E. because it reported 'Not Modified' via its '/* @NotModified */' output parameter and skipped its results using RETURN
        private readonly SqlMapper.GridReader _reader;
        private readonly ParametersVisitor _parameters;
        #endregion

        #region Properties
        // The generated accessor returns 'Not Modified' without reading, if the statement returned no result set
        public override bool IsConsumed => _reader?.IsConsumed ?? _parameters.IsNotModified;
        // Without the 'Not Modified' marker, a missing result set is still an error, just like with Dapper's grid reader
        private SqlMapper.GridReader Reader => _reader ?? throw new InvalidOperationException("No columns were selected");
        #endregion

        #region Constructor
        public DapperGridResultReader(SqlMapper.GridReader reader, string commandText, CommandType commandType, ParametersVisitor parameters, DbProviderAdapter dbProviderAdapter, DatabaseAccessorOptions options, CancellationToken cancellationToken) : base(commandText, commandType, parameters, dbProviderAdapter, options, cancellationToken)
        {
            _reader = reader;
            _parameters = parameters;
        }
        #endregion

        #region IMultipleResultReader Members
        protected override IEnumerable<T> ReadMany<T>()
        {
            DecoratedTypeMap.Adapt<T>();
            return Reader.Read<T>();
        }
        protected override IEnumerable<T> ReadMany<T>(bool buffered)
        {
            DecoratedTypeMap.Adapt<T>();
            return Reader.Read<T>(buffered);
        }

        protected override Task<IEnumerable<T>> ReadManyAsync<T>()
        {
            DecoratedTypeMap.Adapt<T>();
            return Reader.ReadAsync<T>();
        }
        protected override Task<IEnumerable<T>> ReadManyAsync<T>(bool buffered)
        {
            DecoratedTypeMap.Adapt<T>();
            return Reader.ReadAsync<T>(buffered);
        }

        protected override IEnumerable<TReturn> ReadMany<TReturn>(Type[] types, Func<object[], TReturn> map, string splitOn, bool buffered)
        {
            DecoratedTypeMap.Adapt(types);
            return Reader.Read(types, map, splitOn, buffered);
        }

        // NOTE: Apparently there is no async overload in Dapper using multimap
        //protected override Task<IEnumerable<TReturn>> ReadManyAsync<TReturn>(Type[] types, Func<object[], TReturn> map, string splitOn, bool buffered)
        //{
        //    DecoratedTypeMap.Adapt(types);
        //    return _reader.ReadAsync(types, map, splitOn, buffered);
        //}
        #endregion

        #region IDisposable Members
        public override void Dispose()
        {
            _reader?.Dispose();
        }
        #endregion
    }
}