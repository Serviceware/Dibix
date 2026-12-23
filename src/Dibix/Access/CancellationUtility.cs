using System;
using System.Threading;

namespace Dibix
{
    internal static class CancellationUtility
    {
        // SqlClient does not throw an OperationCanceledException, if a running command is cancelled, but a SqlException with this error number
        private const int CancelledSqlErrorNumber = 0;

        public static bool TryCreateException(Exception exception, DbProviderAdapter dbProviderAdapter, CancellationToken cancellationToken, out OperationCanceledException cancellationException)
        {
            cancellationException = null;

            if (!cancellationToken.IsCancellationRequested)
                return false;

            Exception actualException = exception is AggregateException aggregateException ? aggregateException.InnerException : exception;

            // An actual SQL error can still occur, even though the token was cancelled
            if (actualException is not OperationCanceledException && dbProviderAdapter.TryGetSqlErrorNumber(actualException) != CancelledSqlErrorNumber)
                return false;

            cancellationException = new OperationCanceledException("The operation was canceled.", actualException, cancellationToken);
            return true;
        }
    }
}