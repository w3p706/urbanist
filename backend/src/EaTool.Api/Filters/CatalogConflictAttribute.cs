using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EaTool.Api.Filters;

public sealed class CatalogConflictAttribute : ExceptionFilterAttribute
{
    internal const string Message = "Der Katalog wurde gleichzeitig geändert. Bitte neu laden und erneut versuchen.";

    internal static bool IsConflict(Exception exception) =>
        exception is DbUpdateConcurrencyException ||
        exception.GetBaseException() is PostgresException { SqlState: "23505" or "23503" or "40001" or "40P01" };

    public override void OnException(ExceptionContext context)
    {
        if (IsConflict(context.Exception))
        {
            context.Result = new ConflictObjectResult(new { message = Message });
            context.ExceptionHandled = true;
        }
    }
}
