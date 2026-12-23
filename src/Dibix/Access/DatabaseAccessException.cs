using System;
using System.Data;
using System.Globalization;
#if NETFRAMEWORK
using System.Runtime.Serialization;
using System.Security;
#endif

namespace Dibix
{
#if NETFRAMEWORK
    // Required to cross AppDomain boundaries, which only exist in .NET Framework
    [Serializable]
#endif
    public sealed class DatabaseAccessException : Exception
    {
        private readonly string _parameterDumpTruncated;
        private readonly string _tSqlDebugStatementTruncated;

        public CommandType CommandType { get; }
        public string CommandText { get; }
        // Not serializable, therefore null after crossing an AppDomain boundary (.NET Framework). See ParameterDump for the values.
        public ParametersVisitor Parameters { get; }
        public string ParameterDump { get; }
        public string TSqlDebugStatement { get; }
        public DatabaseAccessErrorCode AdditionalErrorCode { get; }
        public int? SqlErrorNumber { get; }

        private DatabaseAccessException(string message, CommandType commandType, string commandText, ParametersVisitor parameters, string parameterDump, string parameterDumpTruncated, string tSqlDebugStatement, string tSqlDebugStatementTruncated, DatabaseAccessErrorCode additionalErrorCode, int? sqlErrorNumber, Exception innerException) : base(message, innerException)
        {
            _parameterDumpTruncated = parameterDumpTruncated;
            _tSqlDebugStatementTruncated = tSqlDebugStatementTruncated;
            CommandType = commandType;
            CommandText = commandText;
            Parameters = parameters;
            ParameterDump = parameterDump;
            TSqlDebugStatement = tSqlDebugStatement;
            AdditionalErrorCode = additionalErrorCode;
            SqlErrorNumber = sqlErrorNumber;
        }

#if NETFRAMEWORK
        private DatabaseAccessException(SerializationInfo info, StreamingContext context) : base(info, context)
        {
            _parameterDumpTruncated = info.GetString(nameof(_parameterDumpTruncated));
            _tSqlDebugStatementTruncated = info.GetString(nameof(_tSqlDebugStatementTruncated));
            CommandType = (CommandType)info.GetInt32(nameof(CommandType));
            CommandText = info.GetString(nameof(CommandText));
            ParameterDump = info.GetString(nameof(ParameterDump));
            TSqlDebugStatement = info.GetString(nameof(TSqlDebugStatement));
            AdditionalErrorCode = (DatabaseAccessErrorCode)info.GetInt32(nameof(AdditionalErrorCode));
            SqlErrorNumber = (int?)info.GetValue(nameof(SqlErrorNumber), typeof(object));
        }

        [SecurityCritical]
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue(nameof(_parameterDumpTruncated), _parameterDumpTruncated);
            info.AddValue(nameof(_tSqlDebugStatementTruncated), _tSqlDebugStatementTruncated);
            info.AddValue(nameof(CommandType), (int)CommandType);
            info.AddValue(nameof(CommandText), CommandText);
            info.AddValue(nameof(ParameterDump), ParameterDump);
            info.AddValue(nameof(TSqlDebugStatement), TSqlDebugStatement);
            info.AddValue(nameof(AdditionalErrorCode), (int)AdditionalErrorCode);
            info.AddValue(nameof(SqlErrorNumber), SqlErrorNumber);
        }
#endif

        public override string ToString()
        {
            string additionalInfo = _tSqlDebugStatementTruncated ?? _parameterDumpTruncated;

            if (additionalInfo?.Length > 0)
            {
                additionalInfo = $@"

Debug statement:
{additionalInfo}";
            }

            string text = $"{base.ToString()}{additionalInfo}";
            return text;
        }

        internal static DatabaseAccessException Create(CommandType commandType, string commandText, ParametersVisitor parameters, Exception innerException, int? sqlErrorNumber, bool collectTSqlDebugStatement, bool collectUdtParameterValues)
        {
            return Create(innerException.Message, commandType, commandText, parameters, innerException, additionalErrorCode: DatabaseAccessErrorCode.None, sqlErrorNumber, collectTSqlDebugStatement, collectUdtParameterValues);
        }
        internal static DatabaseAccessException Create(string message, CommandType commandType, string commandText, ParametersVisitor parameters, DatabaseAccessErrorCode additionalErrorCode, bool collectTSqlDebugStatement, bool collectUdtParameterValues)
        {
            return Create(message, commandType, commandText, parameters, innerException: null, additionalErrorCode, sqlErrorNumber: null, collectTSqlDebugStatement, collectUdtParameterValues);
        }
        internal static DatabaseAccessException Create(DatabaseAccessErrorCode errorCode, string commandText, CommandType commandType, ParametersVisitor parameters, bool collectTSqlDebugStatement, bool collectUdtParameterValues, params object[] args)
        {
            string message = String.Format(CultureInfo.InvariantCulture, GetExceptionMessageTemplate(errorCode), args);
            return Create(message, commandType, commandText, parameters, errorCode, collectTSqlDebugStatement, collectUdtParameterValues);
        }
        private static DatabaseAccessException Create(string message, CommandType commandType, string commandText, ParametersVisitor parameters, Exception innerException, DatabaseAccessErrorCode additionalErrorCode, int? sqlErrorNumber, bool collectTSqlDebugStatement, bool collectUdtParameterValues)
        {
            string newMessage = @$"{message}
CommandType: {commandType}
CommandText: {(commandType == CommandType.StoredProcedure ? commandText : "<Inline>")}";

            string parameterDump = CollectParameterDump(parameters, truncate: false, collectUdtParameterValues);
            string parameterDumpTruncated = CollectParameterDump(parameters, truncate: true, collectUdtParameterValues);
            string tSqlDebugStatement = null;
            string tSqlDebugStatementTruncated = null;
            if (collectTSqlDebugStatement)
            {
                tSqlDebugStatement = CollectTSqlDebugStatement(commandType, commandText, parameters, truncate: false, collectUdtParameterValues);
                tSqlDebugStatementTruncated = CollectTSqlDebugStatement(commandType, commandText, parameters, truncate: true, collectUdtParameterValues);
            }
            return new DatabaseAccessException(newMessage, commandType, commandText, parameters, parameterDump, parameterDumpTruncated, tSqlDebugStatement, tSqlDebugStatementTruncated, additionalErrorCode, sqlErrorNumber, innerException);
        }

        // The diagnostics are collected while handling the original error, which must not be replaced by an error in the diagnostics
        private static string CollectParameterDump(ParametersVisitor parameters, bool truncate, bool collectUdtParameterValues)
        {
            try { return SqlDiagnosticsUtility.CollectParameterDump(parameters, truncate, collectUdtParameterValues); }
            catch (Exception exception) { return FormatCollectError(exception); }
        }
        private static string CollectTSqlDebugStatement(CommandType commandType, string commandText, ParametersVisitor parameters, bool truncate, bool collectUdtParameterValues)
        {
            try { return TSqlDebugStatementFormatter.CollectTSqlDebugStatement(commandType, commandText, parameters, truncate, collectUdtParameterValues); }
            catch (Exception exception) { return FormatCollectError(exception); }
        }
        private static string FormatCollectError(Exception exception) => $"-- <FAILED TO COLLECT: {exception.GetType()}: {exception.Message}>";

        private static string GetExceptionMessageTemplate(DatabaseAccessErrorCode errorCode) => errorCode switch
        {
            DatabaseAccessErrorCode.SequenceContainsNoElements => "Sequence contains no elements",
            DatabaseAccessErrorCode.SequenceContainsMoreThanOneElement => "Sequence contains more than one element",
            _ => throw new ArgumentOutOfRangeException(nameof(errorCode), errorCode, null)
        };
    }
}