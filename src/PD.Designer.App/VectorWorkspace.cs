using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private void OpenVectorWorkspace(DesignResource entry)
    {
        var artwork = entry.Value.LiteralValue as DesignVectorArtwork ??
            VectorAuthoring.FromAsset((VectorAsset)_session.Realization.Model.Resources.Get(entry.Id));
        var page = new DockPanel();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Height = 33 };
        var tree = new TreeView { Height = 172, AccessibleName = "Artwork hierarchy" };
        var status = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var pane = new StackPanel { Spacing = 5, Padding = new(5) };
        var inspector = new Border();
        var surface = new VectorWorkspaceSurface(artwork, Compile);
        bool syncing = false;
        Dock(page, DockSide.Top, toolbar);
        Dock(page, DockSide.Bottom, status);
        Dock(page, DockSide.Right, new ScrollViewer { Content = pane, Width = 300,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

        var tools = Enum.GetValues<VectorTool>();
        var tool = new ListBox { Items = [.. tools.Select(item => new SelectionItem(ToolName(item)))], SelectedIndex = 0,
            Width = 149, AccessibleName = "Vector drawing tool" };
        Dock(page, DockSide.Left, tool);
        page.AddChild(surface);
        tool.SelectionChanged += (_, e) => { if (e.NewValue >= 0) { surface.Tool = tools[e.NewValue]; } };
        toolbar.AddChild(ActionButton("Fit", new(surface.Fit)));
        toolbar.AddChild(ActionButton("Undo", new(() => ReplayVector(undo: true))));
        toolbar.AddChild(ActionButton("Redo", new(() => ReplayVector(undo: false))));
        toolbar.AddChild(Toggle("Grid", true, state => { surface.Grid = state; surface.InvalidateRender(); }));
        toolbar.AddChild(Toggle("Snap", false, state => surface.Snap = state));
        toolbar.AddChild(Toggle("Align", false, state => surface.SnapToAlignment = state));
        toolbar.AddChild(ActionButton("Group", new(Group)));
        toolbar.AddChild(ActionButton("Duplicate", new(Duplicate)));
        toolbar.AddChild(ActionButton("Delete", new(Delete)));
        surface.Rejected += error => status.Text = error;
        surface.Committing = Commit;
        surface.SelectionChanged += SynchronizeSelection;
        tree.SelectionChanged += (_, e) =>
        {
            if (!syncing && Guid.TryParse(e.NewValue, out Guid id) && tree.SelectedId == e.NewValue) { surface.Select([id]); }
        };

        pane.AddChild(Label("Layers"));
        pane.AddChild(tree);
        pane.AddChild(Commands(("Show or hide", () => LayerFlag(true)), ("Lock or unlock", () => LayerFlag(false))));
        pane.AddChild(Commands(("Move earlier", () => MoveLayer(-1)), ("Move later", () => MoveLayer(1))));
        var pointX = Editor("Selected point X", "", pane);
        var pointY = Editor("Selected point Y", "", pane);
        surface.PointSelectionChanged += ReadPoint;
        surface.SelectionChanged += ReadPoint;
        pane.AddChild(ActionButton("Apply point coordinates", new(() => RunAuthoring(() =>
        {
            if (!surface.TryEditSelectedPoint(new(ReadNumber(pointX.Text), ReadNumber(pointY.Text))))
            {
                status.Text = "Select one editable control or interpolation point.";
            }
        }, status))));
        pane.AddChild(inspector);
        RefreshTree();
        status.Text = "Drag to create. Select a shape to edit its points. Ctrl selects multiple, and middle drag pans.";
        ShowPanel("Vector artwork — " + entry.Name, new(1100, 690), page,
            ("Close", null), ("Use on selected controls", () => ApplyResource(entry.Id)));

        VectorAsset Compile(DesignVectorArtwork value)
        {
            var document = _session.Document with
            {
                ResourceLibrary = _session.Document.ResourceLibrary.SetItem(entry.Id,
                    entry with { Value = new DesignLiteral<DesignVectorArtwork>(value) })
            };
            return (VectorAsset)new DesignResources(document, _registry).Get(entry.Id);
        }

        bool Commit(DesignVectorArtwork next)
        {
            if (ReferenceEquals(next, artwork) || next == artwork) { return false; }
            if (!_session.TryApply(new DesignEdit.SetResourceEntry(entry with { Value = new DesignLiteral<DesignVectorArtwork>(next) }),
                out string? error))
            {
                status.Text = error ?? "The artwork was rejected.";
                return false;
            }
            artwork = next;
            surface.SetArtwork(artwork);
            RefreshTree();
            status.Text = "Updated artwork.";
            return true;
        }

        void ReplayVector(bool undo)
        {
            if (undo ? !_session.TryUndo(out string? error) : !_session.TryRedo(out error))
            {
                status.Text = error ?? (undo ? "Nothing to undo." : "Nothing to redo.");
                return;
            }
            if (_session.Document.ResourceLibrary.GetValueOrDefault(entry.Id)?.Value.LiteralValue is DesignVectorArtwork updated)
            {
                artwork = updated;
            }
            else
            {
                artwork = new(artwork.Viewport, artwork.Root with { Children = [] });
            }
            surface.SetArtwork(artwork);
            RefreshTree();
            status.Text = undo ? "Undid artwork edit." : "Redid artwork edit.";
        }

        void RefreshTree()
        {
            syncing = true;
            try
            {
                tree.Items = [Item(artwork.Root)];
                foreach (var layer in VectorWorkspaceSurface.Nodes(artwork.Root))
                {
                    if (layer.Node is DesignVectorGroup) { tree.TrySetExpanded(layer.Node.Id.ToString("D"), true); }
                }
                tree.SelectedId = surface.Selected.IsEmpty ? null : surface.Selected[^1].ToString("D");
            }
            finally { syncing = false; }
            RefreshInspector();

            TreeItem Item(DesignVectorNode node) => node switch
            {
                DesignVectorGroup group => new(group.Id.ToString("D"), State(group.Id, "Group"), [.. group.Children.Select(Item)]),
                DesignVectorShape shape => new(shape.Id.ToString("D"), State(shape.Id, NameOf(shape))),
                _ => throw new DesignRejection("Unknown vector node.")
            };

            string State(Guid id, string name) => name + (surface.IsHidden(id) ? " · hidden" : "") +
                (surface.IsLocked(id) ? " · locked" : "");
        }

        void SynchronizeSelection()
        {
            syncing = true;
            try { tree.SelectedId = surface.Selected.IsEmpty ? null : surface.Selected[^1].ToString("D"); }
            finally { syncing = false; }
            RefreshInspector();
        }

        void RefreshInspector()
        {
            var fields = new StackPanel { Spacing = 3 };
            inspector.Child = fields;
            if (surface.Selected.IsEmpty) { fields.AddChild(Label("Select a shape or group.")); return; }
            Guid id = surface.Selected[^1];
            if (!surface.CanEditLayer(id)) { fields.AddChild(Label("This layer is hidden or locked.")); return; }
            var selected = VectorWorkspaceSurface.Nodes(artwork.Root).First(item => item.Node.Id == id).Node;
            var opacity = Editor("Opacity", Number(selected.Opacity), fields);
            var transform = Editor("Affine m11, m12, m21, m22, x, y",
                Csv(selected.Transform.M11, selected.Transform.M12, selected.Transform.M21, selected.Transform.M22,
                    selected.Transform.OffsetX, selected.Transform.OffsetY), fields);
            var rotation = Editor("Rotate (degrees around local origin)", "0", fields);
            var clipChoice = ResourceChoices(resource => resource.Kind is DesignResourceKind.VectorArtwork or DesignResourceKind.Icon);
            fields.AddChild(Label("Clip from first path in resource")); fields.AddChild(clipChoice.Control);
            var clearClip = Toggle("Clear clipping", false, _ => { });
            fields.AddChild(clearClip);
            Action? editShape = null;
            Func<DesignVectorShape, DesignVectorShape> applyShape = shape => shape;
            if (selected is DesignVectorShape authored)
            {
                var fill = new BrushEditor { Brush = ResolvePaint(authored.Fill), ShowPickers = true };
                var stroke = new BrushEditor { Brush = ResolvePaint(authored.Stroke), ShowPickers = true };
                var fillResource = ResourceChoices(resource => resource.Kind == DesignResourceKind.Brush);
                var strokeResource = ResourceChoices(resource => resource.Kind == DesignResourceKind.Brush);
                DrawingBrush? fillBrush = fill.Brush, strokeBrush = stroke.Brush;
                bool fillEdited = false, strokeEdited = false;
                fill.EditCommitted += (_, args) => { fillBrush = args.NewValue; fillEdited = true; };
                stroke.EditCommitted += (_, args) => { strokeBrush = args.NewValue; strokeEdited = true; };
                var width = Editor("Stroke width", Number(authored.StrokeStyle?.Width ?? 2), fields);
                var cap = EnumChoices(authored.StrokeStyle?.Cap ?? StrokeCap.Butt);
                var join = EnumChoices(authored.StrokeStyle?.Join ?? StrokeJoin.Miter);
                var miter = Editor("Miter limit", Number(authored.StrokeStyle?.MiterLimit ?? 4), fields);
                fields.AddChild(Label("Line cap")); fields.AddChild(cap.Control);
                fields.AddChild(Label("Line join")); fields.AddChild(join.Control);
                var fillOpacity = Editor("Fill opacity", Number(authored.Fill?.Opacity ?? 1), fields);
                var strokeOpacity = Editor("Stroke opacity", Number(authored.Stroke?.Opacity ?? 1), fields);
                fields.AddChild(Label("Named fill brush")); fields.AddChild(fillResource.Control);
                fields.AddChild(Label("Named stroke brush")); fields.AddChild(strokeResource.Control);
                var rule = EnumChoices((authored.Geometry as VectorGeometry.Path)?.Shape.FillRule ?? FillRule.NonZero);
                fields.AddChild(Label("Fill rule")); fields.AddChild(rule.Control);
                fields.AddChild(Label("Edit fill brush")); fields.AddChild(fill);
                fields.AddChild(Label("Edit stroke brush")); fields.AddChild(stroke);
                applyShape = shape =>
                {
                    var newFill = Paint(shape.Fill, fillBrush, fillEdited, fillResource.Selected(), ReadNumber(fillOpacity.Text));
                    var newStroke = Paint(shape.Stroke, strokeBrush, strokeEdited, strokeResource.Selected(), ReadNumber(strokeOpacity.Text));
                    var geometry = shape.Geometry is VectorGeometry.Path path && path.Shape.FillRule != rule.Selected()
                        ? new VectorGeometry.Path(new(path.Shape.Contours.ToArray(), rule.Selected())) : shape.Geometry;
                    return shape with
                    {
                        Geometry = geometry, Fill = newFill, Stroke = newStroke,
                        StrokeStyle = newStroke is null ? null : new StrokeStyle(ReadNumber(width.Text), cap.Selected(), join.Selected(), ReadNumber(miter.Text))
                    };
                };
                if (authored.Geometry is VectorGeometry.Path)
                {
                    editShape = () => AddPathInspector(fields, authored, next => Replace(id, _ => next), artwork.Viewport, status,
                        link => surface.TangentLink = link);
                }
            }
            fields.AddChild(ActionButton("Apply appearance and transform", new(() => RunAuthoring(() =>
            {
                var values = Numbers(transform.Text, 6);
                var map = new Affine2D(values[0], values[1], values[2], values[3], values[4], values[5]);
                double degrees = ReadNumber(rotation.Text);
                if (degrees != 0) { map = Affine2D.CreateRotation(degrees / 180 * Math.PI).Then(map); }
                VectorClip? clip = clearClip.IsChecked ? null : selected.Clip;
                if (clipChoice.Selected() is Guid clipId)
                {
                    var clipAsset = (VectorAsset)_session.Realization.Model.Resources.Get(clipId);
                    clip = FirstClip(clipAsset.Root, Affine2D.Identity) ?? throw new DesignRejection("The clip resource needs a path.");
                }
                double alpha = ReadNumber(opacity.Text);
                Replace(id, node => node switch
                {
                    DesignVectorGroup group => group with { Opacity = alpha, Transform = map, Clip = clip },
                    DesignVectorShape shape => applyShape(shape) with { Opacity = alpha, Transform = map, Clip = clip },
                    _ => node
                });
            }, status))));
            editShape?.Invoke();
        }

        DrawingBrush? ResolvePaint(DesignVectorPaint? paint) => paint is null ? null :
            _session.Realization.Model.Resources.Resolve<DrawingBrush>(paint.Brush);

        static DesignVectorPaint? Paint(DesignVectorPaint? original, DrawingBrush? editor, bool edited, Guid? reference, double opacity)
        {
            DesignValue? value = reference is Guid id ? new DesignResourceIdReference(id) :
                edited ? (editor is null ? null : new DesignLiteral<DrawingBrush>(editor)) : original?.Brush;
            return value is null ? null : new(value, original?.BrushToLocal ?? Affine2D.Identity, opacity,
                original?.Interpolation ?? VectorGradientInterpolation.PremultipliedSrgb);
        }

        void Replace(Guid id, Func<DesignVectorNode, DesignVectorNode> change)
        {
            var root = (DesignVectorGroup)VectorWorkspaceSurface.Rewrite(artwork.Root, node => node.Id == id ? change(node) : node);
            Commit(artwork with { Root = root });
        }

        void ReadPoint()
        {
            var point = surface.ActivePoint;
            pointX.Text = point is { } at ? Number(at.Position.X) : "";
            pointY.Text = point is { } current ? Number(current.Position.Y) : "";
        }

        void LayerFlag(bool visibility)
        {
            surface.ToggleLayer(surface.Selected.LastOrDefault(), visibility);
            RefreshTree();
        }

        void MoveLayer(int delta)
        {
            Guid id = surface.Selected.LastOrDefault();
            if (!surface.CanEditLayer(id)) { return; }
            var parent = ParentOf(id);
            if (parent is null) { return; }
            int index = parent.Children.IndexOf(parent.Children.First(child => child.Id == id));
            int next = index + delta;
            if ((uint)next >= (uint)parent.Children.Length) { return; }
            var child = parent.Children[index];
            Replace(parent.Id, _ => parent with { Children = parent.Children.RemoveAt(index).Insert(next, child) });
        }

        DesignVectorGroup? ParentOf(Guid id) =>
            VectorWorkspaceSurface.Nodes(artwork.Root).Select(entry => entry.Node).OfType<DesignVectorGroup>()
                .FirstOrDefault(group => group.Children.Any(child => child.Id == id));

        void Group()
        {
            if (surface.Selected.Length < 2) { status.Text = "Ctrl-select contiguous artwork siblings to group."; return; }
            var ids = surface.Selected;
            if (!ids.All(surface.CanEditLayer)) { return; }
            var parent = VectorWorkspaceSurface.Nodes(artwork.Root).Select(item => item.Node).OfType<DesignVectorGroup>()
                .FirstOrDefault(group => ids.All(id => group.Children.Any(child => child.Id == id)));
            if (parent is null) { status.Text = "Select siblings in the same group."; return; }
            var indices = parent.Children.Select((child, index) => (child, index)).Where(item => ids.Contains(item.child.Id)).ToArray();
            if (indices[^1].index - indices[0].index + 1 != indices.Length)
            {
                status.Text = "Select contiguous siblings to preserve drawing order.";
                return;
            }
            Guid id = Guid.NewGuid();
            var group = new DesignVectorGroup(id, Affine2D.Identity, 1, null, [.. indices.Select(item => item.child)]);
            int start = indices[0].index;
            Replace(parent.Id, _ => parent with { Children = parent.Children.RemoveRange(start, indices.Length).Insert(start, group) });
            surface.Select([id]);
        }

        void Duplicate()
        {
            var current = surface.Selected.LastOrDefault();
            if (!surface.CanEditLayer(current)) { return; }
            var parent = ParentOf(current);
            if (parent is null) { return; }
            int index = parent.Children.IndexOf(parent.Children.First(child => child.Id == current));
            var copy = VectorWorkspaceSurface.Transform(Clone(parent.Children[index]), Affine2D.CreateTranslation(10, 10));
            Replace(parent.Id, _ => parent with { Children = parent.Children.Insert(index + 1, copy) });
            surface.Select([copy.Id]);
        }

        void Delete()
        {
            var ids = surface.Selected;
            if (ids.IsEmpty || ids.Contains(artwork.Root.Id) || !ids.All(surface.CanEditLayer)) { return; }
            var root = (DesignVectorGroup)VectorWorkspaceSurface.Rewrite(artwork.Root, node => node is DesignVectorGroup group
                ? group with { Children = [.. group.Children.Where(child => !ids.Contains(child.Id))] } : node);
            if (Commit(artwork with { Root = root })) { surface.Select([]); }
        }
    }

    private void AddPathInspector(StackPanel fields, DesignVectorShape node, Action<DesignVectorShape> apply, Rect2D viewport,
        TextBlock status, Action<VectorTangentLink> setLink)
    {
        var path = ((VectorGeometry.Path)node.Geometry).Shape;
        var contour = Editor("Contour index (one-based)", "1", fields);
        var segment = Editor("Segment index (one-based)", "1", fields);
        var parameters = Editor("Segment parameters", "", fields);
        fields.AddChild(new TextBlock
        {
            Text = "Spline: degree; closure; knots; weights. Arc: radii and angles in turns. Rational: weight. Catmull–Rom: parameterization; boundary.",
            Wrap = TextWrap.WordOrGrapheme
        });
        var tangent = EnumChoices(VectorTangentLink.Independent);
        fields.AddChild(Label("Cubic handle linking")); fields.AddChild(tangent.Control);
        tangent.Control.SelectionChanged += (_, _) => setLink(tangent.Selected());
        fields.AddChild(ActionButton("Read parameters", new(() => RunAuthoring(() =>
        {
            var (selected, start) = Current();
            parameters.Text = selected switch
            {
                CurvePathSegment2D { Curve: SplineCurve2D spline } => string.Join("; ",
                    spline.Definition.Degree.ToString(CultureInfo.InvariantCulture),
                    spline.IsPeriodic ? "periodic" : spline.IsClosed ? "closed" : "open",
                    Csv(spline.Definition.Knots.ToArray()), Csv(spline.Definition.Weights.ToArray())),
                CurvePathSegment2D { Curve: CatmullRomCurve2D catmull } => $"{catmull.Parameterization}; {catmull.Boundary}",
                CurvePathSegment2D { Curve: CircularArc2D arc } => Csv(arc.Radius, arc.StartTurns, arc.SweepTurns),
                CurvePathSegment2D { Curve: EllipticalArc2D arc } =>
                    Csv(arc.RadiusX, arc.RadiusY, arc.RotationTurns, arc.StartTurns, arc.SweepTurns),
                EllipticalArcSegment2D arc => $"{Csv(arc.RadiusX, arc.RadiusY, arc.RotationTurns)}; {arc.LargeArc}; {arc.SweepPositive}",
                RationalQuadraticBezierSegment2D rational => Number(rational.Weight),
                _ => ""
            };
            Curve2D curve = selected is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(start, selected);
            status.Text = FormattableString.Invariant(
                $"Domain {curve.Domain.Minimum:R} to {curve.Domain.Maximum:R} · curve closed {curve.IsClosed} · periodic {curve.IsPeriodic} · contour closed {path.Contours[Index(contour)].IsClosed}");
        }, status))));
        fields.AddChild(ActionButton("Apply mathematical parameters", new(() => RunAuthoring(() =>
            apply(VectorAuthoring.EditSegment(node, Index(contour), Index(segment), (_, selected) =>
                [ReplaceParameters(selected, parameters.Text)])), status))));
        fields.AddChild(ActionButton("Toggle contour closure", new(() => RunAuthoring(() =>
        {
            var contours = path.Contours.ToArray();
            int index = Index(contour);
            var old = contours[index];
            contours[index] = new(old.Start, old.Segments.ToArray(), !old.IsClosed);
            apply(node with { Geometry = new VectorGeometry.Path(new(contours, path.FillRule)) });
        }, status))));
        fields.AddChild(ActionButton("Add contour", new(() =>
        {
            double x = viewport.X + viewport.Width * .35, y = viewport.Y + viewport.Height * .35;
            var extra = new PathContour2D(new(x, y), [new LinePathSegment2D(new(x + 45, y)),
                new LinePathSegment2D(new(x + 45, y + 40)), new LinePathSegment2D(new(x, y + 40))], true);
            apply(node with { Geometry = new VectorGeometry.Path(new([.. path.Contours, extra], path.FillRule)) });
        })));
        fields.AddChild(ActionButton("Remove contour", new(() => RunAuthoring(() =>
        {
            int index = Index(contour);
            _ = path.Contours[index];
            apply(node with { Geometry = new VectorGeometry.Path(new(
                path.Contours.Where((_, i) => i != index).ToArray(), path.FillRule)) });
        }, status))));
        var parameter = Editor("Split parameter", ".5", fields);
        fields.AddChild(ActionButton("Split interval, preserve shape", new(() => RunAuthoring(() =>
            apply(VectorAuthoring.EditSegment(node, Index(contour), Index(segment), (start, selected) =>
                VectorAuthoring.Split(start, selected, ReadNumber(parameter.Text)))), status))));
        var point = Editor("Point index (one-based)", "2", fields);
        fields.AddChild(ActionButton("Insert point (shape edit)", new(() => EditPoint(true))));
        fields.AddChild(ActionButton("Remove point (shape edit)", new(() => EditPoint(false))));

        (PathSegment2D Segment, Point2D Start) Current()
        {
            var item = path.Contours[Index(contour)];
            int index = Index(segment);
            return (item.Segments[index], index > 0 ? item.Segments[index - 1].End : item.Start);
        }

        void EditPoint(bool insert) => RunAuthoring(() =>
        {
            apply(VectorAuthoring.EditSegment(node, Index(contour), Index(segment), (start, selected) =>
            {
                int at = Index(point);
                if (selected is LinePathSegment2D)
                {
                    return insert ? [new LinePathSegment2D(new(double.Lerp(start.X, selected.End.X, .5),
                        double.Lerp(start.Y, selected.End.Y, .5))), selected] : [];
                }
                if (selected is CurvePathSegment2D { Curve: CatmullRomCurve2D catmull })
                {
                    var points = catmull.Points.ToList();
                    if (insert)
                    {
                        var a = points[at - 1]; var b = points[at];
                        points.Insert(at, new(double.Lerp(a.X, b.X, .5), double.Lerp(a.Y, b.Y, .5)));
                    }
                    else { points.RemoveAt(at); }
                    return [new CurvePathSegment2D(new CatmullRomCurve2D(points.ToArray(), catmull.Parameterization, catmull.Boundary))];
                }
                throw new DesignRejection("Point insertion and removal are available on line and Catmull–Rom segments.");
            }));
        }, status);
    }

    private static PathSegment2D ReplaceParameters(PathSegment2D segment, string text)
    {
        string[] parts = text.Split(';', StringSplitOptions.TrimEntries);
        switch (segment)
        {
            case CurvePathSegment2D { Curve: SplineCurve2D spline } when parts.Length == 4:
                int degree = int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture);
                double[] knots = Numbers(parts[2]), weights = Numbers(parts[3]);
                var definition = parts[1] switch
                {
                    "periodic" => SplineDefinition.UniformPeriodic(spline.ControlPoints.Count, degree, weights),
                    "open" or "closed" => new SplineDefinition(degree, knots, weights),
                    _ => throw new FormatException("Use open, closed, or periodic.")
                };
                if (definition.IsPeriodic && knots.Length != 0 && !definition.Knots.SequenceEqual(knots))
                {
                    throw new FormatException("Clear the knot field to regenerate uniform periodic knots, or supply the exact uniform periodic knots.");
                }
                return new CurvePathSegment2D(new SplineCurve2D(definition, spline.ControlPoints.ToArray(), parts[1] == "closed"));
            case CurvePathSegment2D { Curve: CatmullRomCurve2D catmull } when parts.Length == 2:
                return new CurvePathSegment2D(new CatmullRomCurve2D(catmull.Points.ToArray(),
                    Enum.Parse<CatmullRomParameterization>(parts[0]), Enum.Parse<CatmullRomBoundary>(parts[1])));
            case CurvePathSegment2D { Curve: CircularArc2D arc }:
                var circular = Numbers(text, 3);
                return new CurvePathSegment2D(new CircularArc2D(arc.Center, circular[0], circular[1], circular[2]));
            case CurvePathSegment2D { Curve: EllipticalArc2D arc }:
                var elliptic = Numbers(text, 5);
                return new CurvePathSegment2D(new EllipticalArc2D(arc.Center, elliptic[0], elliptic[1], elliptic[2], elliptic[3], elliptic[4]));
            case EllipticalArcSegment2D arc when parts.Length == 3:
                var values = Numbers(parts[0], 3);
                return new EllipticalArcSegment2D(arc.End, values[0], values[1], values[2], bool.Parse(parts[1]), bool.Parse(parts[2]));
            case RationalQuadraticBezierSegment2D rational:
                return new RationalQuadraticBezierSegment2D(rational.Control, rational.End, ReadNumber(text));
            default: throw new DesignRejection("Use the appropriate definition fields for this segment.");
        }
    }

    private static VectorClip? FirstClip(VectorNode node, Affine2D parent)
    {
        var transform = node.Transform.Then(parent);
        return node switch
        {
            VectorShape { Geometry: VectorGeometry.Path path } => new VectorClip(path.Shape, transform),
            VectorGroup group => group.Children.Select(child => FirstClip(child, transform)).FirstOrDefault(clip => clip is not null),
            _ => null
        };
    }

    private static string NameOf(DesignVectorShape shape) => shape.Geometry is VectorGeometry.Path path
        ? (path.Shape.Contours.FirstOrDefault()?.Segments.FirstOrDefault() switch
        {
            CurvePathSegment2D { Curve: SplineCurve2D spline } => spline.Definition.Weights.Count == 0 ? "B-spline" : "NURBS",
            CurvePathSegment2D { Curve: CatmullRomCurve2D } => "Catmull–Rom",
            CubicBezierSegment2D => "Cubic Bézier",
            QuadraticBezierSegment2D => "Quadratic Bézier",
            RationalQuadraticBezierSegment2D => "Rational quadratic",
            _ => "Path"
        }) : shape.Geometry.GetType().Name;

    private static string ToolName(VectorTool tool) => tool switch
    {
        VectorTool.Cubic => "Cubic Bézier",
        VectorTool.Quadratic => "Quadratic Bézier",
        VectorTool.Nurbs => "NURBS",
        VectorTool.BSpline => "B-spline",
        VectorTool.CatmullRom => "Catmull–Rom",
        _ => tool.ToString()
    };

    private static DesignVectorNode Clone(DesignVectorNode node) => node switch
    {
        DesignVectorGroup group => group with { Id = Guid.NewGuid(), Children = [.. group.Children.Select(Clone)] },
        DesignVectorShape shape => shape with { Id = Guid.NewGuid() },
        _ => node
    };

    private static TextBox Editor(string title, string value, StackPanel panel)
    {
        var field = Field(title, value);
        panel.AddChild(Label(title));
        panel.AddChild(field);
        return field;
    }

    private static (ComboBox Control, Func<T> Selected) EnumChoices<T>(T value) where T : struct, Enum
    {
        var entries = Enum.GetValues<T>();
        var field = new ComboBox { Items = [.. entries.Select(entry => new SelectionItem(entry.ToString()))],
            SelectedIndex = Math.Max(0, Array.IndexOf(entries, value)) };
        return (field, () => entries[Math.Max(0, field.SelectedIndex)]);
    }

    private static int Index(TextBox field) => checked(int.Parse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture) - 1);
    private static string Csv(params double[] values) => string.Join(", ", values.Select(Number));
    private static double[] Numbers(string text, int? count = null)
    {
        double[] values = string.IsNullOrWhiteSpace(text) ? [] :
            text.Split(',', StringSplitOptions.TrimEntries).Select(ReadNumber).ToArray();
        if (count is int expected && values.Length != expected) { throw new FormatException($"Enter {expected} comma-separated numbers."); }
        return values;
    }
}
