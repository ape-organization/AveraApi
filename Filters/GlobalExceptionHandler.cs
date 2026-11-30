using Microsoft.AspNetCore.Diagnostics;

namespace PharmacyAPI.Filters
{
    /// <summary>
    /// Last-resort handler for exceptions the controllers don't catch.
    /// Errors are logged in full, but the client only gets a generic
    /// message (exception details used to be sent back in responses).
    /// </summary>
    public sealed class GlobalExceptionHandler : IExceptionHandler
    {
        // Not a real HTTP status; nginx's convention for "client went away".
        private const int ClientClosedRequest = 499;

        private readonly ILogger<GlobalExceptionHandler> _logger;

        public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
        {
            _logger = logger;
        }

        public async ValueTask<bool> TryHandleAsync(
            HttpContext httpContext,
            Exception exception,
            CancellationToken cancellationToken)
        {
            // The client disconnected: nobody will read a response
            // and it isn't a server error worth logging.
            if (exception is OperationCanceledException &&
                httpContext.RequestAborted.IsCancellationRequested)
            {
                httpContext.Response.StatusCode = ClientClosedRequest;
                return true;
            }

            // Our services throw KeyNotFoundException with a user-facing message.
            if (exception is KeyNotFoundException)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;

                await httpContext.Response.WriteAsJsonAsync(
                    new { message = exception.Message },
                    cancellationToken);

                return true;
            }

            _logger.LogError(
                exception,
                "Unhandled exception for {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path);

            httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

            await httpContext.Response.WriteAsJsonAsync(
                new { message = "حدث خطأ غير متوقع، حاول مرة أخرى" },
                cancellationToken);

            return true;
        }
    }
}
