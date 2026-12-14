using System.Collections.Generic;
using System.Data;

namespace Dibix
{
    internal static class SingleExtensions
    {
        internal static T Single<T>(this IEnumerable<T> result, string commandText, CommandType commandType, ParametersVisitor parameters, bool defaultIfEmpty, bool collectTSqlDebugStatement, bool dumpParameters)
        {
            // The statement returned without a result, because it reported 'Not Modified' via its '/* @NotModified */' output parameter.
            // The cardinality is therefore not validated and the generated accessor returns the ETag instead of the result.
            if (parameters.IsNotModified)
                return default;

            using IEnumerator<T> enumerator = result.GetEnumerator();

            T current;

            if (enumerator.MoveNext())
            {
                current = enumerator.Current;
                if (enumerator.MoveNext())
                    throw DatabaseAccessException.Create(DatabaseAccessErrorCode.SequenceContainsMoreThanOneElement, commandText, commandType, parameters, collectTSqlDebugStatement, dumpParameters);
            }
            else if (defaultIfEmpty)
            {
                return default;
            }
            else
            {
                throw DatabaseAccessException.Create(DatabaseAccessErrorCode.SequenceContainsNoElements, commandText, commandType, parameters, collectTSqlDebugStatement, dumpParameters);
            }

            return current;
        }
    }
}