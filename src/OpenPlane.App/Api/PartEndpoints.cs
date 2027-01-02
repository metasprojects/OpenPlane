using OpenPlane.App.Services;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Design;

namespace OpenPlane.App.Api;

/// <summary>"Make this a wing": model parts become the look of working parts, and the pieces they are cut into can be tried out.</summary>
public static class PartEndpoints
{
    /// <summary>A preview with more triangles than this is answered without its pieces (the page keeps the model still).</summary>
    private const int MostTriangles = 1_500_000;

    public static void Map(WebApplication app, OpenPlaneServices s)
    {
        // Fits a wing, tail, fin, control surface, landing gear leg or body into shapes (ids, kind; kind "all": whatever their names say), or a wing to its model again.
        app.MapPost("/api/builder/make-part", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<MakeRequest>(req);
            string kind = (body.Kind ?? "").Trim().ToLowerInvariant();
            var r = await Task.Run(() => !string.IsNullOrEmpty(body.Again) ? MakePart.FitAgain(body.Spec, body.Again) : kind == MakePart.All ? MakePart.MakeAll(body.Spec, body.Ids) : MakePart.Make(body.Spec, body.Ids, kind));
            return ApiJson.Ok(new
            {
                wings = r.Wings, gear = r.Gear, fuselages = r.Fuselages, remove = r.Remove, select = r.Select, message = r.Message, notes = r.Notes,
                shapes = r.Shapes.Select(x => new { id = x.Id, covers = x.Covers, motion = x.Motion }),
            });
        });

        // The models of wings, cut up as the game has them: what each piece turns with, so the page can move it.
        app.MapPost("/api/builder/covers", async (HttpRequest req) =>
        {
            var body = await ApiJson.Body<ApiJson.SpecRequest>(req);
            var meshes = s.Meshes.Get(body.MeshSet) ?? throw new UserFacingException("mesh_set_unknown", 409);
            return ApiJson.Ok(await Task.Run(() => Pieces(DesignGenerator.Generate(body.Spec, meshes))));
        });
    }

    private static object Pieces(GeneratedPlane plane)
    {
        var d = plane.Design;
        var looks = plane.Meshes.Where(m => m.Role == MeshData.Cover && m.Covers?.Wing != null).ToList();
        if (looks.Sum(m => m.Triangles.Length / 3) > MostTriangles) return new { pieces = Array.Empty<object>(), too_big = true };
        return new
        {
            too_big = false,
            pieces = looks.Select(m =>
            {
                var w = d.Wings[m.Covers!.Wing!.Value];
                var s = m.Covers.Surface is int si ? w.Surfaces[si] : null;
                // Triangle by triangle, those of one material together, as the page draws them.
                var order = Enumerable.Range(0, m.Triangles.Length / 3).OrderBy(t => t < m.TriangleMaterials.Length ? m.TriangleMaterials[t] : 0).ToList();
                var at = order.SelectMany(t => new[] { m.Triangles[t * 3], m.Triangles[t * 3 + 1], m.Triangles[t * 3 + 2] }).ToList();
                var groups = new List<object>();
                for (int i = 0; i < order.Count;)
                {
                    int slot = order[i] < m.TriangleMaterials.Length ? m.TriangleMaterials[order[i]] : 0, j = i;
                    while (j < order.Count && (order[j] < m.TriangleMaterials.Length ? m.TriangleMaterials[order[j]] : 0) == slot) j++;
                    groups.Add(new { start = i * 3, count = (j - i) * 3, material = m.Materials != null && slot >= 0 && slot < m.Materials.Length ? m.Materials[slot] : -1 });
                    i = j;
                }
                return new
                {
                    name = m.Name, positions = Bytes(at, m.Vertices, 3), pictures = m.HasPictureUvs() ? Bytes(at, m.PictureUvs!, 2) : null, groups,
                    hinge = s != null ? Hinge(s.RootLeading, s.TipLeading, s.RootTrailing, s.TipTrailing, s.Edge == "leading" ? 1 : 0)
                        : w.Inputs is { Count: > 0 } ? Hinge(w.RootLeading, w.TipLeading, w.RootTrailing, w.TipTrailing, 0.25) : null,
                    inputs = s?.Inputs ?? w.Inputs, travel = s != null ? Math.Max(Math.Abs(s.MinDeg), Math.Abs(s.MaxDeg)) : (double?)null, leading = s != null && s.Edge == "leading", role = s?.Role,
                };
            }).ToList(),
        };
    }

    /// <summary>The line a piece turns about, this share of the way back along its chord.</summary>
    private static double[][] Hinge(double[] rootLead, double[] tipLead, double[] rootTrail, double[] tipTrail, double back)
        => new[] { (rootLead, rootTrail), (tipLead, tipTrail) }.Select(e => Enumerable.Range(0, 3).Select(i => e.Item1[i] + (e.Item2[i] - e.Item1[i]) * back).ToArray()).ToArray();

    private static byte[] Bytes(List<int> at, float[] of, int each)
    {
        var made = new float[at.Count * each];
        for (int i = 0; i < at.Count; i++) for (int k = 0; k < each; k++) made[i * each + k] = of[at[i] * each + k];
        var bytes = new byte[made.Length * 4];
        Buffer.BlockCopy(made, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>The control surfaces a wing with a model still draws itself, by wing part: (panel of that part, surface of that panel).</summary>
    public static Dictionary<string, List<int[]>> Bare(PlaneSpec spec, GeneratedPlane plane)
    {
        var made = new Dictionary<string, List<int[]>>();
        var worn = CoverDef.Worn(plane.Meshes);
        foreach (var w in spec.Wings.Where(w => !string.IsNullOrEmpty(w.Id) && (spec.Shapes ?? new List<ShapeSpec>()).Any(s => s?.Covers?.Part == w.Id)))
        {
            if (!plane.PanelsByItem.TryGetValue(w.Id, out var at)) continue;
            var list = made[w.Id] = new List<int[]>();
            for (int p = 0; p < at.count; p++)
            {
                if (!worn.Contains((at.first + p, -1))) list.Add(new[] { p, -1 });
                for (int i = 0; i < plane.Design.Wings[at.first + p].Surfaces.Count; i++)
                    if (!CoverDef.Wears(worn, plane.Design.Wings[at.first + p], at.first + p, i)) list.Add(new[] { p, i });
            }
        }
        return made;
    }

    public sealed class MakeRequest
    {
        public PlaneSpec Spec { get; set; } = new();
        public List<string> Ids { get; set; } = new();
        public string? Kind { get; set; }
        /// <summary>A wing to fit to its model again, instead of making a part.</summary>
        public string? Again { get; set; }
    }
}
