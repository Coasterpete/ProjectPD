using PD.Geometry;

namespace PD.Core;

public partial class Visual
{
    public static readonly Property<double> OpacityProperty = Property<double>.Register<Visual>(nameof(Opacity),
        new(1, PropertyEffects.Render, value => value is >= 0 and <= 1, PropertyValueOptions.Styleable)
        { IsAnimatable = true });
    public static readonly Property<Vector2D> TranslationProperty = Property<Vector2D>.Register<Visual>(
        nameof(Translation), new(default, PropertyEffects.Render | PropertyEffects.HitTest, null,
            PropertyValueOptions.Styleable) { IsAnimatable = true });
    public static readonly Property<Vector2D> ScaleProperty = Property<Vector2D>.Register<Visual>(
        nameof(Scale), new(new(1, 1), PropertyEffects.Render | PropertyEffects.HitTest,
            value => value.X > 0 && value.Y > 0, PropertyValueOptions.Styleable) { IsAnimatable = true });
    public static readonly Property<double> RotationRadiansProperty = Property<double>.Register<Visual>(
        nameof(RotationRadians), new(0, PropertyEffects.Render | PropertyEffects.HitTest, double.IsFinite,
            PropertyValueOptions.Styleable) { IsAnimatable = true });

    public double Opacity { get => GetValue(OpacityProperty); set => SetValue(OpacityProperty, value); }
    public Vector2D Translation { get => GetValue(TranslationProperty); set => SetValue(TranslationProperty, value); }
    public Vector2D Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
    public double RotationRadians { get => GetValue(RotationRadiansProperty); set => SetValue(RotationRadiansProperty, value); }

    internal event Action<bool>? RuntimeAttachmentChanged;
    internal double PresentationOpacity { get; private set; } = 1;
    private bool _hasPresentationComponents;

    internal Affine2D ReadPresentationTransform()
    {
        Affine2D local = LocalTransform;
        if (!_hasPresentationComponents) { return local; }
        Vector2D scale = Scale;
        double angle = RotationRadians;
        Vector2D translation = Translation;
        if (scale != new Vector2D(1, 1)) { local = SnapshotTransform.Compose(local, Affine2D.CreateScale(scale.X, scale.Y)); }
        if (angle != 0) { local = SnapshotTransform.Compose(local, Affine2D.CreateRotation(angle)); }
        if (translation != default)
        {
            local = SnapshotTransform.Compose(local, Affine2D.CreateTranslation(translation.X, translation.Y));
        }
        return local;
    }

    private void UpdatePresentationComponents() =>
        _hasPresentationComponents = Scale != new Vector2D(1, 1) || RotationRadians != 0 || Translation != default;
}
