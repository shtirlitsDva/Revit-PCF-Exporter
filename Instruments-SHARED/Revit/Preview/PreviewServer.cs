using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Geometry;
using Shared.Theme;

namespace Norsyn.Instruments.Revit.Preview;

/// <summary>A member's mesh in world feet as captured, and the member frame it was captured in.</summary>
internal sealed record MemberMesh(IReadOnlyList<XYZ> Vertices, IReadOnlyList<int> Triangles, IReadOnlyList<int> Lines, MemberFrame CapturedIn);

/// <summary>Fill and edge colours of the preview, resolved from the central theme when a preview is shown.</summary>
internal readonly record struct PreviewColours(ColorWithTransparency Fill, ColorWithTransparency Edge)
{
    /// <summary>Brush.Accent (faces, see-through) and Brush.Accent.Hover (edges). A missing key is a defect in the theme.</summary>
    public static PreviewColours FromTheme() => new(Colour("Brush.Accent", transparency: 110), Colour("Brush.Accent.Hover", transparency: 0));

    private static ColorWithTransparency Colour(string themeKey, uint transparency)
    {
        System.Windows.Media.Color c = ThemeManager.GetBrush(themeKey) is SolidColorBrush brush
            ? brush.Color
            : throw new InvalidOperationException($"The central theme has no colour {themeKey}.");
        return new ColorWithTransparency(c.R, c.G, c.B, transparency);
    }
}

/// <summary>
/// The jig preview (spec, placement: "DirectContext3D server"). Draws the captured member meshes moved to the current
/// layout. Registered while the place panel is open; shows nothing unless a preview is set.
/// Revit calls <see cref="RenderScene"/> as a callback: its one guard hides the preview and reports, so a drawing fault
/// never reaches Revit.
/// </summary>
internal sealed class PreviewServer(Action<string> report) : IDirectContext3DServer
{
    private static readonly Guid Id = new("6E2B0C49-3D1F-4F7B-9A2E-5C8D41B7A913");

    private PreviewColours colours;
    private Maybe<Document> document = Maybe<Document>.None;
    private IReadOnlyList<MemberMesh> meshes = [];
    private IReadOnlyList<MemberFrame> current = [];
    private Maybe<Buffers> buffers = Maybe<Buffers>.None;
    private Outline bounds = new(XYZ.Zero, XYZ.Zero);

    public bool IsShowing => meshes.Count > 0;

    public void Show(Document doc, IReadOnlyList<MemberMesh> captured, IReadOnlyList<MemberFrame> frames)
    {
        colours = PreviewColours.FromTheme();
        document = doc;
        meshes = captured;
        Move(frames);
    }

    /// <summary>Moves every member to its frame in the current layout (same order as captured).</summary>
    public void Move(IReadOnlyList<MemberFrame> frames)
    {
        current = frames;
        buffers.Tap(b => b.Dispose());
        buffers = Maybe<Buffers>.None;
        bounds = Bounds();
    }

    public void Hide()
    {
        meshes = [];
        current = [];
        buffers.Tap(b => b.Dispose());
        buffers = Maybe<Buffers>.None;
    }

    /// <summary>
    /// Registers the server. A server with the same id left behind by an earlier load (DevReload) is removed first, so
    /// exactly one preview server is ever active.
    /// </summary>
    public static void Register(PreviewServer server)
    {
        if (ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) is not MultiServerService service)
            return;
        if (service.IsRegisteredServerId(Id))
            service.RemoveServer(Id);
        service.AddServer(server);
        List<Guid> active = [.. service.GetActiveServerIds().Where(g => g != Id), Id];
        service.SetActiveServers(active);
    }

    /// <summary>
    /// Removes this server, and only this one: all sessions share the id, and a closed session's last job may run after
    /// a new session registered its own server, which must stay.
    /// </summary>
    public static void Unregister(PreviewServer server)
    {
        if (ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) is MultiServerService service
            && service.IsRegisteredServerId(Id)
            && ReferenceEquals(service.GetServer(Id), server))
            service.RemoveServer(Id);
    }

    public Guid GetServerId() => Id;
    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
    public string GetName() => "Norsyn Instruments preview";
    public string GetVendorId() => "Norsyn";
    public string GetDescription() => "Live preview of the instrument being placed.";
    public string GetApplicationId() => "";
    public string GetSourceId() => "";
    public bool UsesHandles() => false;
    public bool UseInTransparentPass(View view) => true;

    /// <summary>A Revit callback, so it has its own guard; a model closed meanwhile simply draws nothing.</summary>
    public bool CanExecute(View view)
    {
        try
        {
            return IsShowing && document.HasValue && document.Value.IsValidObject && view.Document.Equals(document.Value)
                   && view is View3D or ViewPlan or ViewSection;
        }
        catch (Exception ex)
        {
            Hide();
            report($"The preview could not be drawn ({ex.GetType().Name}: {ex.Message}); placing still works.");
            return false;
        }
    }

    public Outline GetBoundingBox(View view) => bounds; // a field read, nothing can throw

    public void RenderScene(View view, DisplayStyle displayStyle)
    {
        try
        {
            if (!IsShowing) return;
            if (buffers.HasNoValue)
                buffers = Buffers.Build(WorldMeshes(), colours);
            // Faces in the transparent pass, edges in the opaque pass.
            PrimitiveType wanted = DrawContext.IsTransparentPass() ? PrimitiveType.TriangleList : PrimitiveType.LineList;
            foreach (Batch batch in buffers.Value.Batches.Where(b => b.Primitive == wanted))
                DrawContext.FlushBuffer(batch.Vertices, batch.VertexCount, batch.Indices, batch.IndexCount, batch.Format, batch.Effect,
                    batch.Primitive, 0, batch.PrimitiveCount);
        }
        catch (Exception ex)
        {
            Hide();
            report($"The preview could not be drawn ({ex.GetType().Name}: {ex.Message}); placing still works.");
        }
    }

    private IEnumerable<(IReadOnlyList<XYZ> Vertices, MemberMesh Mesh)> WorldMeshes() =>
        meshes.Zip(current, (mesh, frame) => ((IReadOnlyList<XYZ>)[.. mesh.Vertices.Select(v =>
            RevitModel.ToXyz(MemberFrame.Move(RevitModel.ToVec(v), mesh.CapturedIn, frame)))], mesh));

    private Outline Bounds()
    {
        List<XYZ> all = [.. WorldMeshes().SelectMany(m => m.Vertices)];
        if (all.Count == 0) return new Outline(XYZ.Zero, XYZ.Zero);
        return new Outline(
            new XYZ(all.Min(p => p.X), all.Min(p => p.Y), all.Min(p => p.Z)),
            new XYZ(all.Max(p => p.X), all.Max(p => p.Y), all.Max(p => p.Z)));
    }

    /// <summary>One GPU draw: a vertex buffer, its 16-bit index buffer and how to draw it.</summary>
    private sealed record Batch(
        VertexBuffer Vertices, int VertexCount, IndexBuffer Indices, int IndexCount,
        VertexFormat Format, EffectInstance Effect, PrimitiveType Primitive, int PrimitiveCount) : IDisposable
    {
        public void Dispose()
        {
            Vertices.Dispose();
            Indices.Dispose();
            Format.Dispose();
            Effect.Dispose();
        }
    }

    /// <summary>
    /// The GPU batches of one layout. Indices are 16-bit, so primitives are split into batches of at most
    /// <see cref="MaxVerticesPerBatch"/> vertices (detailed vendor families can exceed 65 535 on their own).
    /// </summary>
    private sealed class Buffers(IReadOnlyList<Batch> batches) : IDisposable
    {
        private const int MaxVerticesPerBatch = 60_000;

        public IReadOnlyList<Batch> Batches { get; } = batches;

        public static Buffers Build(IEnumerable<(IReadOnlyList<XYZ> Vertices, MemberMesh Mesh)> world, PreviewColours colours)
        {
            var batches = new List<Batch>();
            foreach ((IReadOnlyList<XYZ> vertices, MemberMesh mesh) in world)
            {
                batches.AddRange(Split(vertices, mesh.Triangles, 3).Select(c => Make(c.Vertices, c.Indices, 3, colours.Fill)));
                batches.AddRange(Split(vertices, mesh.Lines, 2).Select(c => Make(c.Vertices, c.Indices, 2, colours.Edge)));
            }
            return new Buffers(batches);
        }

        /// <summary>Re-indexes primitives into chunks that each use fewer than the batch limit of vertices.</summary>
        private static IEnumerable<(List<XYZ> Vertices, List<int> Indices)> Split(IReadOnlyList<XYZ> source, IReadOnlyList<int> indices, int perPrimitive)
        {
            var map = new Dictionary<int, int>();
            var vertices = new List<XYZ>();
            var local = new List<int>();
            for (int i = 0; i + perPrimitive - 1 < indices.Count; i += perPrimitive)
            {
                if (vertices.Count + perPrimitive > MaxVerticesPerBatch)
                {
                    yield return (vertices, local);
                    map = [];
                    vertices = [];
                    local = [];
                }
                for (int k = 0; k < perPrimitive; k++)
                {
                    int index = indices[i + k];
                    Maybe<int> known = map.TryFind(index);
                    int mapped = known.HasValue ? known.Value : vertices.Count;
                    if (known.HasNoValue)
                    {
                        map[index] = mapped;
                        vertices.Add(source[index]);
                    }
                    local.Add(mapped);
                }
            }
            if (local.Count > 0)
                yield return (vertices, local);
        }

        private static Batch Make(List<XYZ> vertices, List<int> indices, int perPrimitive, ColorWithTransparency colour)
        {
            int floats = vertices.Count * VertexPositionColored.GetSizeInFloats();
            var vertexBuffer = new VertexBuffer(floats);
            vertexBuffer.Map(floats);
            VertexStreamPositionColored stream = vertexBuffer.GetVertexStreamPositionColored();
            foreach (XYZ p in vertices) stream.AddVertex(new VertexPositionColored(p, colour));
            vertexBuffer.Unmap();

            int primitives = indices.Count / perPrimitive;
            int shorts = primitives * (perPrimitive == 3 ? IndexTriangle.GetSizeInShortInts() : IndexLine.GetSizeInShortInts());
            var indexBuffer = new IndexBuffer(shorts);
            indexBuffer.Map(shorts);
            if (perPrimitive == 3)
            {
                IndexStreamTriangle triangles = indexBuffer.GetIndexStreamTriangle();
                for (int i = 0; i < indices.Count; i += 3) triangles.AddTriangle(new IndexTriangle(indices[i], indices[i + 1], indices[i + 2]));
            }
            else
            {
                IndexStreamLine lines = indexBuffer.GetIndexStreamLine();
                for (int i = 0; i < indices.Count; i += 2) lines.AddLine(new IndexLine(indices[i], indices[i + 1]));
            }
            indexBuffer.Unmap();

            return new Batch(vertexBuffer, vertices.Count, indexBuffer, shorts,
                new VertexFormat(VertexFormatBits.PositionColored), new EffectInstance(VertexFormatBits.PositionColored),
                perPrimitive == 3 ? PrimitiveType.TriangleList : PrimitiveType.LineList, primitives);
        }

        public void Dispose()
        {
            foreach (Batch batch in Batches) batch.Dispose();
        }
    }
}
