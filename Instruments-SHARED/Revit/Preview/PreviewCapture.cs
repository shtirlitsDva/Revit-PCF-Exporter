using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Revit.Preview;

/// <summary>
/// Captures the preview of a layout (spec, placement step 2): builds the real chains in a transaction, reads their
/// geometry, rolls back. Called once per pick, before the pick waits, so nothing is modelled while it waits.
/// </summary>
internal static class PreviewCapture
{
    private static readonly Options GeometryOptions = new() { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false };

    public static Result<IReadOnlyList<MemberMesh>, InstrumentsError> Capture(
        Document doc, Pipe host, PipeFrame pipe, IReadOnlyList<MemberPlacement> members)
    {
        using var transaction = new Transaction(doc, "Instruments preview");
        UnitResult<InstrumentsError> started = RevitModel.Start(transaction, "the preview");
        if (started.IsFailure)
            return started.Error;
        try
        {
            var meshes = new List<MemberMesh>();
            foreach (MemberPlacement member in members)
            {
                Result<IReadOnlyList<ElementId>, InstrumentsError> built = ChainBuilder.Build(doc, host, pipe, member);
                if (built.IsFailure)
                    return built.Error;
                meshes.Add(MeshOf(doc, built.Value, MemberFrame.Of(member, pipe)));
            }
            return meshes;
        }
        finally
        {
            transaction.RollBack();
        }
    }

    private static MemberMesh MeshOf(Document doc, IReadOnlyList<ElementId> ids, MemberFrame frame)
    {
        var vertices = new List<XYZ>();
        var triangles = new List<int>();
        var lines = new List<int>();
        foreach (Element element in ids.Select(doc.GetElement).Where(e => e is not null))
            Collect(element.get_Geometry(GeometryOptions), vertices, triangles, lines);
        return new MemberMesh(vertices, triangles, lines, frame);
    }

    private static void Collect(GeometryElement? geometry, List<XYZ> vertices, List<int> triangles, List<int> lines)
    {
        if (geometry is null) return;
        foreach (GeometryObject item in geometry)
        {
            switch (item)
            {
                case GeometryInstance instance:
                    Collect(instance.GetInstanceGeometry(), vertices, triangles, lines);
                    break;
                case Solid { Volume: > 0 } solid:
                    foreach (Face face in solid.Faces) AddMesh(face.Triangulate(), vertices, triangles);
                    foreach (Edge edge in solid.Edges) AddPolyline(edge.Tessellate(), vertices, lines);
                    break;
                case Mesh mesh:
                    AddMesh(mesh, vertices, triangles);
                    break;
            }
        }
    }

    private static void AddMesh(Mesh? mesh, List<XYZ> vertices, List<int> triangles)
    {
        if (mesh is null) return;
        int offset = vertices.Count;
        vertices.AddRange(mesh.Vertices);
        for (int i = 0; i < mesh.NumTriangles; i++)
        {
            MeshTriangle t = mesh.get_Triangle(i);
            triangles.Add(offset + (int)t.get_Index(0));
            triangles.Add(offset + (int)t.get_Index(1));
            triangles.Add(offset + (int)t.get_Index(2));
        }
    }

    private static void AddPolyline(IList<XYZ> points, List<XYZ> vertices, List<int> lines)
    {
        int offset = vertices.Count;
        vertices.AddRange(points);
        for (int i = 0; i + 1 < points.Count; i++)
        {
            lines.Add(offset + i);
            lines.Add(offset + i + 1);
        }
    }
}
