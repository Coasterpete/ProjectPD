using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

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
        BrushField? fillField = null, strokeField = null;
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
        pane.AddChild(Commands(("Ungroup", Ungroup), ("Align left", () => Align(false, false)),
            ("Align top", () => Align(true, false))));
        pane.AddChild(Commands(("Distribute X", () => Align(false, true)), ("Distribute Y", () => Align(true, true))));
        var boolean = EnumChoices(PathBooleanOperation.Union);
        pane.AddChild(Label("Boolean operation on two selected layers"));
        pane.AddChild(boolean.Control);
        pane.AddChild(Commands(("Create Boolean result", () => RunAuthoring(Combine, status)),
            ("Create stroke outline", () => RunAuthoring(Outline, status))));
        pane.AddChild(ActionButton("Join open paths", new(() => RunAuthoring(JoinPaths, status))));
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
        // Fill and stroke stay in place while the inspector below rebuilds, so a live brush gesture is not interrupted.
        var paintHeading = Label("Paint");
        Styling.SetClasses(paintHeading, ["heading"]);
        pane.AddChild(paintHeading);
        fillField = new BrushField(this, PaintBinding(fill: true));
        strokeField = new BrushField(this, PaintBinding(fill: false));
        pane.AddChild(fillField.Element);
        pane.AddChild(strokeField.Element);
        pane.AddChild(inspector);
        RefreshTree();
        status.Text = "Drag to create. Select a shape to edit its points. Ctrl selects multiple, and middle drag pans.";
        PresentResourceEditor(entry.Id, "Vector artwork", new(1100, 690), page, Sync,
            ("Close", null), ("Use on selected controls", () => ApplyResource(entry.Id)));

        // Docked editors follow document changes made elsewhere, such as Undo, Redo, or a rename.
        void Sync()
        {
            if (_session.Document.ResourceLibrary.GetValueOrDefault(entry.Id)?.Value.LiteralValue is DesignVectorArtwork updated &&
                !ReferenceEquals(updated, artwork))
            {
                artwork = updated;
                surface.SetArtwork(artwork);
                RefreshTree();
            }
        }

        DesignResource Current() => _session.Document.ResourceLibrary.GetValueOrDefault(entry.Id) ?? entry;

        VectorAsset Compile(DesignVectorArtwork value)
        {
            var document = _session.Document with
            {
                ResourceLibrary = _session.Document.ResourceLibrary.SetItem(entry.Id,
                    Current() with { Value = new DesignLiteral<DesignVectorArtwork>(value) })
            };
            return (VectorAsset)new DesignResources(document, _registry).Get(entry.Id);
        }

        bool Commit(DesignVectorArtwork next)
        {
            if (ReferenceEquals(next, artwork) || next == artwork) { return false; }
            if (!_session.TryApply(new DesignEdit.SetResourceEntry(Current() with { Value = new DesignLiteral<DesignVectorArtwork>(next) }),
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
                DesignVectorGroup group => new(group.Id.ToString("D"), State(group, "Group"), [.. group.Children.Select(Item)]),
                DesignVectorShape shape => new(shape.Id.ToString("D"), State(shape, NameOf(shape))),
                _ => throw new DesignRejection("Unknown vector node.")
            };

            static string State(DesignVectorNode node, string name) => name + (!node.IsVisible ? " · hidden" : "") +
                (node.IsLocked ? " · locked" : "");
        }

        void SynchronizeSelection()
        {
            syncing = true;
            try { tree.SelectedId = surface.Selected.IsEmpty ? null : surface.Selected[^1].ToString("D"); }
            finally { syncing = false; }
            RefreshInspector();
        }

        BrushBinding PaintBinding(bool fill) => new(fill ? "Fill" : "Stroke",
            () => SelectedShape() is { } shape ? $"{NameOf(shape)} · {(fill ? "fill" : "stroke")}" : "",
            () => PaintOf(SelectedShape(), fill)?.Brush,
            () => ResolvePaint(PaintOf(SelectedShape(), fill)),
            value => ShapeEdit(shape => fill
                ? shape with { Fill = WithBrush(shape.Fill, value) }
                : shape with { Stroke = WithBrush(shape.Stroke, value), StrokeStyle = value is null ? null : shape.StrokeStyle ?? new StrokeStyle(2) }),
            AllowNone: true, ResetText: fill ? "No fill" : "No stroke",
            Available: () => SelectedShape() is not null,
            Opacity: () => PaintOf(SelectedShape(), fill)?.Opacity ?? 1,
            EditOpacity: opacity => PaintOf(SelectedShape(), fill) is null ? null :
                ShapeEdit(shape => fill ? shape with { Fill = shape.Fill! with { Opacity = opacity } } : shape with { Stroke = shape.Stroke! with { Opacity = opacity } }),
            Applied: Sync);

        static DesignVectorPaint? PaintOf(DesignVectorShape? shape, bool fill) => shape is null ? null : fill ? shape.Fill : shape.Stroke;

        DesignVectorShape? SelectedShape() => surface.Selected.IsEmpty || !surface.CanEditLayer(surface.Selected[^1]) ? null :
            VectorWorkspaceSurface.Nodes(artwork.Root).FirstOrDefault(item => item.Node.Id == surface.Selected[^1]).Node as DesignVectorShape;

        DesignEdit? ShapeEdit(Func<DesignVectorShape, DesignVectorShape> change)
        {
            if (SelectedShape() is not { } selected || _session.Document.ResourceLibrary.GetValueOrDefault(entry.Id) is not { } current) { return null; }
            var root = (DesignVectorGroup)VectorWorkspaceSurface.Rewrite(artwork.Root, node => node.Id == selected.Id ? change(selected) : node);
            return new DesignEdit.SetResourceEntry(current with { Value = new DesignLiteral<DesignVectorArtwork>(artwork with { Root = root }) });
        }

        static DesignVectorPaint? WithBrush(DesignVectorPaint? original, DesignValue? brush) => brush is null ? null :
            new(brush, original?.BrushToLocal ?? Affine2D.Identity, original?.Opacity ?? 1,
                original?.Interpolation ?? VectorGradientInterpolation.PremultipliedSrgb);

        void RefreshInspector()
        {
            fillField?.Sync();
            strokeField?.Sync();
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
            var pivot = Editor("Transform origin X, Y", Csv(selected.TransformOrigin.X, selected.TransformOrigin.Y), fields);
            var rotation = Editor("Rotate around transform origin (degrees)", "0", fields);
            var clipChoice = ResourceChoices(resource => resource.Kind is DesignResourceKind.VectorArtwork or DesignResourceKind.Icon);
            fields.AddChild(Label("Clip from artwork paths")); fields.AddChild(clipChoice.Control);
            var clearClip = Toggle("Clear clipping", false, _ => { });
            fields.AddChild(clearClip);
            Action? editShape = null;
            Func<DesignVectorShape, DesignVectorShape> applyShape = shape => shape;
            if (selected is DesignVectorShape authored)
            {
                var width = Editor("Stroke width", Number(authored.StrokeStyle?.Width ?? 2), fields);
                var cap = EnumChoices(authored.StrokeStyle?.Cap ?? StrokeCap.Butt);
                var join = EnumChoices(authored.StrokeStyle?.Join ?? StrokeJoin.Miter);
                var miter = Editor("Miter limit", Number(authored.StrokeStyle?.MiterLimit ?? 4), fields);
                fields.AddChild(Label("Line cap")); fields.AddChild(cap.Control);
                fields.AddChild(Label("Line join")); fields.AddChild(join.Control);
                var rule = EnumChoices((authored.Geometry as VectorGeometry.Path)?.Shape.FillRule ?? FillRule.NonZero);
                fields.AddChild(Label("Fill rule")); fields.AddChild(rule.Control);
                applyShape = shape =>
                {
                    var geometry = shape.Geometry is VectorGeometry.Path path && path.Shape.FillRule != rule.Selected()
                        ? new VectorGeometry.Path(new(path.Shape.Contours.ToArray(), rule.Selected())) : shape.Geometry;
                    return shape with
                    {
                        Geometry = geometry,
                        StrokeStyle = shape.Stroke is null ? null : new StrokeStyle(ReadNumber(width.Text), cap.Selected(), join.Selected(), ReadNumber(miter.Text))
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
                var coordinates = Numbers(pivot.Text, 2);
                var origin = new Point2D(coordinates[0], coordinates[1]);
                double degrees = ReadNumber(rotation.Text);
                if (degrees != 0)
                {
                    map = Affine2D.CreateTranslation(-origin.X, -origin.Y).Then(Affine2D.CreateRotation(degrees / 180 * Math.PI))
                        .Then(Affine2D.CreateTranslation(origin.X, origin.Y)).Then(map);
                }
                if (!map.TryInvert(out _)) { throw new DesignRejection("Choose a numerically invertible transform."); }
                VectorClip? clip = clearClip.IsChecked ? null : selected.Clip;
                if (clipChoice.Selected() is Guid clipId)
                {
                    var clipAsset = (VectorAsset)_session.Realization.Model.Resources.Get(clipId);
                    clip = CompoundClip(clipAsset.Root);
                }
                double alpha = ReadNumber(opacity.Text);
                Replace(id, node => node switch
                {
                    DesignVectorGroup group => group with { Opacity = alpha, Transform = map, Clip = clip, TransformOrigin = origin },
                    DesignVectorShape shape => applyShape(shape) with { Opacity = alpha, Transform = map, Clip = clip, TransformOrigin = origin },
                    _ => node
                });
            }, status))));
            editShape?.Invoke();
        }

        DrawingBrush? ResolvePaint(DesignVectorPaint? paint) => paint is null ? null :
            _session.Realization.Model.Resources.Resolve<DrawingBrush>(paint.Brush);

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
            Guid id = surface.Selected.LastOrDefault();
            if (id != artwork.Root.Id && id != Guid.Empty)
            {
                Replace(id, node => visibility ? node with { IsVisible = !node.IsVisible } : node with { IsLocked = !node.IsLocked });
            }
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

        void Ungroup()
        {
            Guid id = surface.Selected.LastOrDefault();
            var parent = ParentOf(id);
            if (parent is null || !surface.CanEditLayer(id) || parent.Children.First(child => child.Id == id) is not DesignVectorGroup group)
            {
                status.Text = "Select an editable group to ungroup.";
                return;
            }
            if (group.Clip is not null || group.Opacity != 1)
            {
                status.Text = "Clear the group's clip and set opacity to 1 before ungrouping. These settings apply to its composite.";
                return;
            }
            RunAuthoring(() =>
            {
                int index = parent.Children.IndexOf(group);
                Replace(parent.Id, _ => parent with { Children = parent.Children.RemoveAt(index).InsertRange(index,
                    group.Children.Select(child => VectorWorkspaceSurface.Transform(child, group.Transform))) });
                surface.Select([.. group.Children.Select(child => child.Id)]);
            }, status);
        }

        void Align(bool vertical, bool distribute) => RunAuthoring(() =>
        {
            var ids = surface.Selected;
            var parent = ParentOf(ids.LastOrDefault());
            if (ids.Length < (distribute ? 3 : 2) || parent is null || !ids.All(surface.CanEditLayer) ||
                !ids.All(id => parent.Children.Any(child => child.Id == id)))
            {
                throw new DesignRejection(distribute ? "Select at least three editable siblings to distribute." :
                    "Select at least two editable siblings to align.");
            }
            var items = parent.Children.Where(child => ids.Contains(child.Id)).Select(child =>
            {
                var rect = VectorWorkspaceSurface.Bounds(child);
                Point2D[] corners = [new(rect.X, rect.Y), new(rect.Right, rect.Y), new(rect.X, rect.Bottom), new(rect.Right, rect.Bottom)];
                var positions = corners.Select(child.Transform.Transform).Select(point => vertical ? point.Y : point.X).ToArray();
                return (child, Start: positions.Min(), End: positions.Max());
            }).OrderBy(item => item.Start).ToArray();
            double gap = distribute ? (items[^1].End - items[0].Start - items.Sum(item => item.End - item.Start)) / (items.Length - 1) : 0;
            double position = items[0].Start;
            var moved = new Dictionary<Guid, DesignVectorNode>();
            foreach (var item in items)
            {
                double offset = position - item.Start;
                moved.Add(item.child.Id, VectorWorkspaceSurface.Transform(item.child, vertical
                    ? Affine2D.CreateTranslation(0, offset) : Affine2D.CreateTranslation(offset, 0)));
                if (distribute) { position += item.End - item.Start + gap; }
            }
            Replace(parent.Id, _ => parent with { Children = [.. parent.Children.Select(child => moved.GetValueOrDefault(child.Id, child))] });
        }, status);

        void Combine()
        {
            var ids = surface.Selected;
            var parent = ParentOf(ids.LastOrDefault());
            if (ids.Length != 2 || !ids.All(surface.CanEditLayer) || parent is null ||
                parent.Children.FirstOrDefault(child => child.Id == ids[0]) is not DesignVectorShape first ||
                parent.Children.FirstOrDefault(child => child.Id == ids[1]) is not DesignVectorShape second)
            {
                throw new DesignRejection("Select two editable sibling shapes. Subtraction uses selection order.");
            }
            Path2D path = RectilinearPathOperations.Combine(Operand(first), Operand(second), boolean.Selected());
            if (path.Contours.Count == 0) { status.Text = "The Boolean result is empty."; return; }
            var result = new DesignVectorShape(Guid.NewGuid(), Affine2D.Identity, 1, null, new VectorGeometry.Path(path),
                first.Fill ?? second.Fill ?? new(new DesignLiteral<DrawingBrush>(new SolidBrush(new(80, 139, 211))),
                    Affine2D.Identity, 1, VectorGradientInterpolation.PremultipliedSrgb), null, null);
            Replace(parent.Id, _ => parent with { Children = parent.Children.Add(result) });
            surface.Select([result.Id]);
        }

        void JoinPaths()
        {
            var ids = surface.Selected;
            var parent = ParentOf(ids.LastOrDefault());
            if (ids.Length != 2 || parent is null || !ids.All(surface.CanEditLayer) ||
                parent.Children.FirstOrDefault(child => child.Id == ids[0]) is not DesignVectorShape first ||
                parent.Children.FirstOrDefault(child => child.Id == ids[1]) is not DesignVectorShape second ||
                first.Transform != second.Transform || first.Geometry is not VectorGeometry.Path firstPath ||
                second.Geometry is not VectorGeometry.Path secondPath || firstPath.Shape.Contours.Count != 1 || secondPath.Shape.Contours.Count != 1)
            {
                throw new DesignRejection("Select two open sibling paths with one contour and the same transform, in joining order.");
            }
            var a = firstPath.Shape.Contours[0]; var b = secondPath.Shape.Contours[0];
            if (a.IsClosed || b.IsClosed || a.Segments.Count == 0 || b.Segments.Count == 0 || a.Segments[^1].End != b.Start)
            {
                throw new DesignRejection("The first path must end exactly at the start of the second path.");
            }
            var path = new Path2D([new(a.Start, [.. a.Segments, .. b.Segments])], firstPath.Shape.FillRule);
            var result = first with { Id = Guid.NewGuid(), Geometry = new VectorGeometry.Path(path) };
            Replace(parent.Id, _ => parent with { Children = parent.Children.Add(result) });
            surface.Select([result.Id]);
        }

        void Outline()
        {
            Guid id = surface.Selected.LastOrDefault();
            var parent = ParentOf(id);
            if (parent is null || !surface.CanEditLayer(id) || parent.Children.First(child => child.Id == id) is not
                DesignVectorShape { Stroke: { } paint, StrokeStyle: { } stroke } shape || stroke.Cap == StrokeCap.Round)
            {
                throw new DesignRejection("Select an editable straight stroke with butt or square caps.");
            }
            LineSegment2D line = shape.Geometry switch
            {
                VectorGeometry.Line straight => straight.Shape,
                VectorGeometry.Path path when path.Shape.Contours.Count == 1 && path.Shape.Contours[0] is { IsClosed: false } contour &&
                    contour.Segments.Count == 1 && contour.Segments[0] is LinePathSegment2D end => new(contour.Start, end.End),
                _ => throw new DesignRejection("Stroke expansion supports a single straight segment.")
            };
            var pathResult = RectilinearPathOperations.OutlineStraightStroke(line, stroke.Width, stroke.Cap == StrokeCap.Square, out double error);
            var result = shape with { Id = Guid.NewGuid(), Geometry = new VectorGeometry.Path(pathResult), Fill = paint, Stroke = null, StrokeStyle = null };
            Replace(parent.Id, _ => parent with { Children = parent.Children.Add(result) });
            surface.Select([result.Id]);
            status.Text = FormattableString.Invariant($"Created a straight outline. Maximum local coordinate error {error:G4}.");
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
        fields.AddChild(Commands(("Insert knot", () => Refine(false)), ("Elevate degree", () => Refine(true)),
            ("Inspect continuity", () => RunAuthoring(() =>
            {
                var (selected, start) = Current();
                Curve2D curve = selected is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(start, selected);
                double at = ReadNumber(parameter.Text);
                var left = curve.Evaluate(at, 3, EvaluationSide.Left);
                var right = curve.Evaluate(at, 3, EvaluationSide.Right);
                status.Text = FormattableString.Invariant($"Guaranteed order {curve.ContinuityAt(at)}. Left position {left.Position}, right position {right.Position}. Available sided derivative orders {left.DerivativeOrder} and {right.DerivativeOrder}.");
            }, status))));
        var point = Editor("Point index (one-based)", "2", fields);
        fields.AddChild(ActionButton("Insert point (shape edit)", new(() => EditPoint(true))));
        fields.AddChild(ActionButton("Remove point (shape edit)", new(() => EditPoint(false))));

        (PathSegment2D Segment, Point2D Start) Current()
        {
            var item = path.Contours[Index(contour)];
            int index = Index(segment);
            return (item.Segments[index], index > 0 ? item.Segments[index - 1].End : item.Start);
        }

        void Refine(bool elevate) => RunAuthoring(() =>
        {
            double error = 0;
            apply(VectorAuthoring.EditSegment(node, Index(contour), Index(segment), (start, selected) =>
            {
                var spline = selected switch
                {
                    CurvePathSegment2D { Curve: SplineCurve2D curve } => curve,
                    QuadraticBezierSegment2D q when elevate => new(SplineDefinition.Clamped(3, 2), [start, q.Control, q.End]),
                    CubicBezierSegment2D c when elevate => new(SplineDefinition.Clamped(4, 3), [start, c.Control1, c.Control2, c.End]),
                    RationalQuadraticBezierSegment2D r when elevate => new(SplineDefinition.Clamped(3, 2, [1, r.Weight, 1]), [start, r.Control, r.End]),
                    _ => throw new DesignRejection("Choose a supported spline segment for this refinement.")
                };
                var result = elevate ? SplineRefinement.ElevateDegree(spline, out error) :
                    SplineRefinement.InsertKnot(spline, ReadNumber(parameter.Text), out error);
                return [new CurvePathSegment2D(result)];
            }));
            status.Text = FormattableString.Invariant($"Maximum coordinate error from storing the refined coefficients: {error:G4}.");
        }, status);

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

    private static Path2D Operand(DesignVectorShape shape)
    {
        if (shape.Clip is not null) { throw new DesignRejection("Use the closed path geometry before clipping as an operand."); }
        var transform = shape.Transform;
        var path = shape.Geometry switch
        {
            VectorGeometry.Path value => value.Shape,
            VectorGeometry.Rectangle value => RectanglePath(value.Bounds),
            _ => throw new DesignRejection("Use rectangles or closed paths made of axis-aligned lines.")
        };
        return new([.. path.Contours.Select(contour => new PathContour2D(transform.Transform(contour.Start),
            [.. contour.Segments.Select(segment => segment is LinePathSegment2D ? new LinePathSegment2D(transform.Transform(segment.End)) :
                throw new DesignRejection("Convert only existing straight-edged paths with this operation."))], contour.IsClosed))], path.FillRule);

        static Path2D RectanglePath(Rect2D rect) => new([new(new(rect.X, rect.Y),
            [new LinePathSegment2D(new(rect.Right, rect.Y)), new LinePathSegment2D(new(rect.Right, rect.Bottom)),
                new LinePathSegment2D(new(rect.X, rect.Bottom))], true)]);
    }

    private static VectorClip CompoundClip(VectorNode root)
    {
        var paths = Paths(root, Affine2D.Identity).ToArray();
        if (paths.Length == 0) { throw new DesignRejection("The clip artwork needs at least one visible path."); }
        var first = paths[0];
        if (paths.Any(value => value.ClipToLocal != first.ClipToLocal || value.Path.FillRule != first.Path.FillRule))
        {
            throw new DesignRejection("Compound clips require a common transform and fill rule. Combine the contours in one path.");
        }
        return new(new([.. paths.SelectMany(value => value.Path.Contours)], first.Path.FillRule), first.ClipToLocal);

        static IEnumerable<VectorClip> Paths(VectorNode node, Affine2D parent)
        {
            if (node.Opacity == 0) { yield break; }
            var transform = node.Transform.Then(parent);
            if (node is VectorShape { Geometry: VectorGeometry.Path path }) { yield return new(path.Shape, transform); }
            else if (node is VectorGroup group)
            {
                foreach (var clip in group.Children.SelectMany(child => Paths(child, transform))) { yield return clip; }
            }
        }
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

    private static (ComboBox Control, Func<T> Selected) EnumChoices<T>(T value, params T[] allowed) where T : struct, Enum
    {
        var entries = allowed.Length == 0 ? Enum.GetValues<T>() : allowed;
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
