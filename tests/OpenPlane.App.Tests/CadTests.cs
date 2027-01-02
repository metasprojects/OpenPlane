using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenPlane.Core.Builder;
using OpenPlane.Core.Builder.Models;
using Xunit;
using Xunit.Abstractions;

namespace OpenPlane.App.Tests;

/// <summary>CAD files: read by the page's own reader (vendor/occt) and its cad.js, then by Core like any other model.</summary>
public class CadTests
{
    private readonly ITestOutputHelper _out;
    public CadTests(ITestOutputHelper o) { _out = o; }

    /// <summary>A box as a STEP file, in millimetres.</summary>
    private static string StepBox(string name, double x, double y, double z)
    {
        var s = new StringBuilder("ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION((''),'2;1');\nFILE_NAME('box','2026-01-01T00:00:00',(''),(''),'','','');\nFILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;\n");
        int n = 0;
        int Add(string line) { s.Append('#').Append(++n).Append('=').Append(line).Append(";\n"); return n; }
        string N(double v) => v.ToString("0.0###", CultureInfo.InvariantCulture);
        int app = Add("APPLICATION_CONTEXT('automotive_design')"), about = Add($"PRODUCT_CONTEXT('',#{app},'mechanical')"), product = Add($"PRODUCT('{name}','{name}','',(#{about}))");
        int made = Add($"PRODUCT_DEFINITION_FORMATION('','',#{product})"), view = Add($"PRODUCT_DEFINITION_CONTEXT('part definition',#{app},'design')"), def = Add($"PRODUCT_DEFINITION('design','',#{made},#{view})");
        int shape = Add($"PRODUCT_DEFINITION_SHAPE('','',#{def})");
        int mm = Add("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))"), rad = Add("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))"), sr = Add("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())");
        int fine = Add($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-05),#{mm},'distance_accuracy_value','')");
        int room = Add($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{fine}))GLOBAL_UNIT_ASSIGNED_CONTEXT((#{mm},#{rad},#{sr}))REPRESENTATION_CONTEXT('',''))");
        var p = Enumerable.Range(0, 8).Select(i => Add($"CARTESIAN_POINT('',({N((i & 1) * x)},{N((i >> 1 & 1) * y)},{N((i >> 2 & 1) * z)}))")).ToArray();
        // (Which corners, and which way the face looks: 1 is x, 2 is y, 3 is z.)
        var faces = new[] { (new[] { 0, 2, 3, 1 }, -3), (new[] { 4, 5, 7, 6 }, 3), (new[] { 0, 1, 5, 4 }, -2), (new[] { 2, 6, 7, 3 }, 2), (new[] { 0, 4, 6, 2 }, -1), (new[] { 1, 3, 7, 5 }, 1) }.Select(f =>
        {
            string Way(int axis, int sign) => $"({string.Join(",", Enumerable.Range(1, 3).Select(k => N(k == axis ? sign : 0)))})";
            int axis = Math.Abs(f.Item2), normal = Add($"DIRECTION('',{Way(axis, Math.Sign(f.Item2))})"), across = Add($"DIRECTION('',{Way(axis % 3 + 1, 1)})");
            int plane = Add($"PLANE('',#{Add($"AXIS2_PLACEMENT_3D('',#{p[f.Item1[0]]},#{normal},#{across})")})"), loop = Add($"POLY_LOOP('',({string.Join(",", f.Item1.Select(i => "#" + p[i]))}))");
            return Add($"FACE_SURFACE('',(#{Add($"FACE_OUTER_BOUND('',#{loop},.T.)")}),#{plane},.T.)");
        }).ToArray();
        int shell = Add($"CLOSED_SHELL('',({string.Join(",", faces.Select(f => "#" + f))}))"), solid = Add($"FACETED_BREP('{name}',#{shell})");
        Add($"SHAPE_DEFINITION_REPRESENTATION(#{shape},#{Add($"FACETED_BREP_SHAPE_REPRESENTATION('',(#{solid}),#{room})")})");
        return s.Append("ENDSEC;\nEND-ISO-10303-21;\n").ToString();
    }

    [Fact]
    public void AStepFileComesInAtItsRealSize()
    {
        var dir = TestPaths.NewScratch("cad");
        try
        {
            var root = Path.Combine(TestPaths.RepoRoot, "src", "OpenPlane.App", "wwwroot");
            string Url(params string[] at) => PreviewParityTests.Js(new Uri(Path.Combine(new[] { root }.Concat(at).ToArray())).AbsoluteUri);
            var r = PreviewParityTests.RunNode(_out, dir, $$"""
                import { createRequire } from 'node:module';
                import { fileURLToPath } from 'node:url';
                const C = await import({{Url("js", "builder", "cad.js")}}), place = {{Url("vendor", "occt", "occt-import-js.js")}};
                const occt = await createRequire(import.meta.url)(fileURLToPath(place))({ locateFile: f => fileURLToPath(new URL(f, place)), print: () => {} });
                const make = (text, kind, more) => { const read = occt.ReadFile(kind, new TextEncoder().encode(text), C.HOW); try { return Buffer.from(C.toGlb(read, 'Bracket file', more)).toString('base64'); } catch (e) { return 'NO: ' + e.message; } };
                const links = "ISO-10303-21;\nDATA;\n#1=DOCUMENT_FILE('TAIL.stp','','',#34,'',$);\nENDSEC;\nEND-ISO-10303-21;\n";
                console.log(JSON.stringify({ box: make(files.box, 'step'), broken: make('this is no CAD file', 'step'), links: make(links, 'step', { others: C.pointsTo(links) }),
                  kinds: ['a.STEP', 'b.stp', 'c.IGS', 'd.brep', 'e.glb'].map(f => (C.CAD_RX.test(f) ? C.cadKind(f) : null)) }));
                """, ("files", new { box = StepBox("Bracket", 1234.5, 800, 300) }));
            if (r == null) return;
            Assert.Equal(new[] { "step", "step", "iges", "brep", null }, r["kinds"]!.Select(k => (string?)k));
            Assert.Contains("couldn't be read", (string)r["broken"]!);
            Assert.Contains("TAIL.stp", (string)r["links"]!);
            var box = (string)r["box"]!;
            Assert.False(box.StartsWith("NO: "), box);
            var scene = ModelReader.Read(Convert.FromBase64String(box), "Bracket.glb");
            Assert.True(scene.ZUp);                      // CAD programs have Z up
            var axes = ModelAxes.For(scene, new ImportOptions());
            Assert.Equal("z", axes.Up);
            var size = ModelPlace.Size(scene, axes).OrderBy(v => v).ToArray();
            Assert.Contains(scene.Nodes, n => n.Name == "Bracket");
            Assert.Equal(0.3, size[0], 3); Assert.Equal(0.8, size[1], 3); Assert.Equal(1.2345, size[2], 3);
        }
        finally { TestPaths.TryDelete(dir); }
    }
}
