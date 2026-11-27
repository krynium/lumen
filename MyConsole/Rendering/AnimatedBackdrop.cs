using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Rendering.Composition;

namespace MyConsole.Rendering;

/// <summary>A background animation that can paint a frame without touching the terminal or the UI thread.</summary>
internal interface ICompositorBackdrop : IRenderEffect, IAnimatedEffect
{
    Action<ImmediateDrawingContext, Rect, double> CreatePainter(Color foreground);
}

/// <summary>Hosts a compositor visual between the background media and the terminal text.</summary>
internal sealed class AnimatedBackdrop : Control
{
    private CompositionCustomVisual? _visual;
    public ICompositorBackdrop? ComposedEffect { get; private set; }

    public AnimatedBackdrop() => IsHitTestVisible = false;

    public void Configure(ICompositorBackdrop? effect, Color foreground, bool shown, bool inactive)
    {
        if (effect is null)
        {
            if (_visual is null) return;
            _visual.SendHandlerMessage(false);
            ElementComposition.SetElementChildVisual(this, null);
            _visual = null;
            ComposedEffect = null;
            return;
        }
        if (_visual is null)
        {
            var compositor = this.GetVisualParent() is { } parent ? ElementComposition.GetElementVisual(parent)?.Compositor : null;
            if (compositor is null) return;
            _visual = compositor.CreateCustomVisual(new Handler());
            ElementComposition.SetElementChildVisual(this, _visual);
            _visual.Size = new((float)Bounds.Width, (float)Bounds.Height);
        }
        var interval = inactive ? effect.FrameInterval * 3 : effect.FrameInterval;
        ComposedEffect = effect;
        _visual.SendHandlerMessage(new Settings(effect.CreatePainter(foreground), shown, interval));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_visual is not null) _visual.Size = new((float)finalSize.Width, (float)finalSize.Height);
        return finalSize;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Configure(null, default, false, false);
        base.OnDetachedFromVisualTree(e);
    }

    private sealed record Settings(Action<ImmediateDrawingContext, Rect, double> Paint, bool Shown, TimeSpan Interval);

    private sealed class Handler : CompositionCustomVisualHandler
    {
        private Settings? _settings;
        private TimeSpan _nextFrame;
        private double _time;

        public override void OnMessage(object message)
        {
            _settings = message as Settings;
            if (_settings is not { Shown: true }) return;
            _nextFrame = CompositionNow;
            OnAnimationFrameUpdate();
        }

        public override void OnAnimationFrameUpdate()
        {
            if (_settings is not { Shown: true } settings) return;
            var now = CompositionNow;
            if (now >= _nextFrame)
            {
                _time = now.TotalSeconds;
                _nextFrame = now + settings.Interval - TimeSpan.FromTicks((now - _nextFrame).Ticks % settings.Interval.Ticks);
                Invalidate();
            }
            RegisterForNextAnimationFrameUpdate();
        }

        public override void OnRender(ImmediateDrawingContext context) =>
            _settings?.Paint(context, GetRenderBounds(), _time);
    }
}
