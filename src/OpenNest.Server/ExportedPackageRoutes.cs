using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.Data;

namespace OpenNest.Server;

/// <summary>
/// <c>/api/exported-packages</c>: what the parts of packages exported with generic names were
/// really called. Adding is idempotent by the client's id: 201 when stored, 200 when it already
/// was, which keeps the first; both answer with the id. Nothing changes or deletes one.
/// </summary>
internal static class ExportedPackageRoutes
{
    private static readonly JsonSerializerOptions PackageOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static void MapExportedPackages(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/exported-packages", (HttpRequest request, NestDatabase db) =>
        {
            var search = "";
            var limit = ExportedPackageRules.MaxLimit;
            foreach (var parameter in request.Query)
            {
                if (parameter.Value.Count != 1)
                    return Results.BadRequest($"{parameter.Key} must be given once.");
                switch (parameter.Key)
                {
                    case "search": search = parameter.Value[0] ?? ""; break;
                    case "limit" when int.TryParse(parameter.Value[0], NumberStyles.None, CultureInfo.InvariantCulture, out var value):
                        limit = value;
                        break;
                    case "limit": return Results.BadRequest("limit must be a whole number.");
                    default: return Results.BadRequest($"Unknown parameter '{parameter.Key}'.");
                }
            }
            return ExportedPackageRules.GetSearchError(search, limit) is { } error
                ? Results.BadRequest(error)
                : Results.Ok(db.SearchExportedPackages(search, limit));
        });

        app.MapGet("/api/exported-packages/names", (NestDatabase db) => Results.Ok(db.ListExportedPackageNames()));

        app.MapPost("/api/exported-packages", async (HttpRequest request, NestDatabase db) =>
        {
            var (json, error) = await DrawingSetRoutes.ReadJson(request, "package", ExportedPackageRules.MaxBodyBytes);
            if (error is not null) return error;

            ExportedPackage? package;
            try { package = JsonSerializer.Deserialize<ExportedPackage>(json!, PackageOptions); }
            catch (JsonException) { return Results.BadRequest("Invalid package JSON."); }
            if (ExportedPackageRules.GetError(package) is { } invalid)
                return Results.BadRequest(invalid);
            var added = db.AddExportedPackage(package!);
            return Results.Json(package!.Id, statusCode: added ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        });
    }
}
