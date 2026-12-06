using Microsoft.AspNetCore.Diagnostics;

namespace Adimarip.Api.Hosting;

/// <summary>Общие шаги HTTP-конвейера: перехват непредвиденных ошибок и заголовки безопасности.</summary>
public static class HttpPipelineExtensions
{
    private const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>
    /// Непредвиденное исключение → 500 с телом { "error": "..." }, как у остальных ошибок API.
    /// Подробности пишутся в лог, а не отдаются клиенту.
    /// </summary>
    public static IApplicationBuilder UseJsonExceptionHandler(this IApplicationBuilder app) =>
        app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
        {
            var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Adimarip.Api.Errors");
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new { error = "Внутренняя ошибка сервера. Повторите попытку позже." });
        }));

    /// <summary>
    /// Те же заголовки, что ставит nginx (frontend/nginx.conf), — для сборки «одним контейнером»,
    /// где интерфейс раздаёт само API. В Development не включаются: CSP мешал бы Swagger UI.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Content-Security-Policy"] = ContentSecurityPolicy;
            await next();
        });
}
