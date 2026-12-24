using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;

namespace OpenPlane.App.Api;

/// <summary>An engine's shape as the game will show it: the part that stands still and the part that turns.</summary>
public static class EngineEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/engines/look", async (HttpRequest req) =>
        {
            var e = (await ApiJson.Body<EngineRequest>(req)).Engine ?? throw new UserFacingException("The request has no engine.");
            var def = DesignGenerator.EngineOf(e);
            object? Shape(MeshData? m) => m == null ? null : new { vertices = m.Vertices, triangles = m.Triangles, triangle_materials = m.TriangleMaterials };
            return ApiJson.Ok(new { parts = new[] { Shape(EngineMesh.Body(def)), Shape(EngineMesh.Spinner(def)), Shape(EngineMesh.Turning(def)) }.Where(p => p != null), materials = EngineMesh.Materials() });
        });
    }

    private sealed class EngineRequest { public EngineSpec? Engine { get; set; } }
}
