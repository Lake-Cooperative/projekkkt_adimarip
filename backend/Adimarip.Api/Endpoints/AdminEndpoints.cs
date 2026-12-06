using Adimarip.Api.Http;
using Adimarip.Api.Security;
using Adimarip.Application.Access;
using Adimarip.Domain.Common;
using static Adimarip.Domain.Access.Permission;

namespace Adimarip.Api.Endpoints;

/// <summary>Учётные записи и кастомные роли.</summary>
public static class AdminEndpoints
{
    /// <summary>Категория журнала изменений прав: кто, когда и что поменял в ролях и учётных записях.</summary>
    private const string AccessAuditCategory = "Adimarip.AccessAudit";

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/admin/users").WithTags("Admin").RequirePermission(UsersManage);
        users.MapGet("/", ListUsersAsync);
        users.MapPost("/", CreateUserAsync);
        users.MapPut("/{username}/role", ChangeRoleAsync);

        app.MapGet("/api/permissions", ListPermissions).WithTags("Admin").RequirePermission(RolesManage, UsersManage);

        var roles = app.MapGroup("/api/roles").WithTags("Admin");
        roles.MapGet("/", ListRolesAsync).RequirePermission(RolesManage, UsersManage);
        roles.MapPost("/", CreateRoleAsync).RequirePermission(RolesManage);
        roles.MapPut("/{name}", UpdateRoleAsync).RequirePermission(RolesManage);
        roles.MapDelete("/{name}", DeleteRoleAsync).RequirePermission(RolesManage);
        return app;
    }

    private static async Task<IResult> ListUsersAsync(UserAdminService service, CancellationToken ct) =>
        Results.Ok(await service.ListAsync(ct));

    private static async Task<IResult> CreateUserAsync(CreateAccountInput input, Actor actor, UserAdminService service,
        ILoggerFactory loggers, CancellationToken ct)
    {
        var result = await service.CreateAsync(input, ct);
        if (result.IsSuccess)
            Audit(loggers).LogInformation("Account {Account} created with role {Role} by {Actor}",
                result.Value.Username, result.Value.Role, actor.Access.Username);
        return result.ToCreated(u => $"/api/admin/users/{Uri.EscapeDataString(u.Username)}");
    }

    private static async Task<IResult> ChangeRoleAsync(string username, ChangeRoleInput input, Actor actor,
        UserAdminService service, ILoggerFactory loggers, CancellationToken ct)
    {
        var result = await service.ChangeRoleAsync(actor.Access, username, input, ct);
        if (result.IsSuccess)
            Audit(loggers).LogInformation("Account {Account} moved to role {Role} by {Actor}",
                username, input.Role, actor.Access.Username);
        return result.ToOk();
    }

    private static IResult ListPermissions(RoleService service) => Results.Ok(service.Catalog());

    private static async Task<IResult> ListRolesAsync(RoleService service, CancellationToken ct) =>
        Results.Ok(await service.ListAsync(ct));

    private static async Task<IResult> CreateRoleAsync(RoleInput input, Actor actor, RoleService service, ILoggerFactory loggers,
        CancellationToken ct)
    {
        var result = await service.CreateAsync(input, ct);
        LogRoleChange(loggers, result, "created", input.Name, input, actor);
        return result.ToCreated(r => $"/api/roles/{r.Name}");
    }

    private static async Task<IResult> UpdateRoleAsync(string name, RoleInput input, Actor actor, RoleService service,
        ILoggerFactory loggers, CancellationToken ct)
    {
        var result = await service.UpdateAsync(actor.Access, name, input, ct);
        LogRoleChange(loggers, result, "updated", name, input, actor);
        return result.ToOk();
    }

    private static async Task<IResult> DeleteRoleAsync(string name, Actor actor, RoleService service, ILoggerFactory loggers,
        CancellationToken ct)
    {
        var result = await service.DeleteAsync(name, ct);
        if (result.IsSuccess)
            Audit(loggers).LogInformation("Role {Role} deleted by {Actor}", name, actor.Access.Username);
        return result.ToNoContent();
    }

    private static void LogRoleChange(ILoggerFactory loggers, Result result, string action, string? role, RoleInput input,
        Actor actor)
    {
        if (!result.IsSuccess) return;
        var permissions = string.Join(", ", input.Permissions ?? []);
        Audit(loggers).LogInformation("Role {Role} {Action} by {Actor}; permissions: {Permissions}",
            role, action, actor.Access.Username, permissions);
    }

    private static ILogger Audit(ILoggerFactory loggers) => loggers.CreateLogger(AccessAuditCategory);
}
