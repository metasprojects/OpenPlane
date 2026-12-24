using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;

namespace OpenPlane.App.Api;

/// <summary>A plane's own missiles and bombs: starting points, the body as the game will show it, and its numbers.</summary>
public static class MunitionEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/munitions/start/{kind}", (string kind) =>
        {
            if (!MunitionDef.Kinds.Contains(kind)) throw new UserFacingException("OpenPlane doesn't know that kind of weapon.", 404);
            return ApiJson.Ok(new { munition = MunitionDef.Start(kind) });
        });

        app.MapPost("/api/munitions/look", async (HttpRequest req) =>
        {
            var m = (await ApiJson.Body<MunitionRequest>(req)).Munition ?? throw new UserFacingException("The request has no weapon.");
            m = m.Clone().Tidy();
            var mesh = MunitionMesh.Build(m, carried: true);
            return ApiJson.Ok(new { vertices = mesh.Vertices, triangles = mesh.Triangles, triangle_materials = mesh.TriangleMaterials, materials = MunitionMesh.Materials(m), numbers = Munitions.Of(m) });
        });
    }

    private sealed class MunitionRequest { public MunitionDef? Munition { get; set; } }
}
