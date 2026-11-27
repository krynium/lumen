using System;
using Avalonia;
using Avalonia.Media;
using SkiaSharp;

namespace MyConsole.Rendering;

public sealed partial class RainEffect
{
    // The texture contains white masks. Position, tilt, scale, tint and opacity vary per particle.
    private sealed class RainAtlas
    {
        public static readonly RainAtlas Shared = new();
        public const int Density = 3;
        public readonly SKImage Image;
        public readonly Sprite[] Streaks = new Sprite[Layers.Length];
        public readonly Sprite[] Ripples = new Sprite[16];
        public readonly Sprite Droplet;

        private RainAtlas()
        {
            using var surface = SKSurface.Create(new SKImageInfo(512, 160, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round };
            for (int i = 0; i < Layers.Length; i++)
            {
                var layer = Layers[i];
                float x = 8 + i * 16, length = (float)layer.Length * Density, y = length + 4;
                Streaks[i] = new Sprite(SKRect.Create(x - 7, 0, 14, y + 4), 7, y);
                paint.StrokeWidth = (float)layer.Width * Density;
                for (int part = 0; part < 3; part++)
                {
                    paint.Color = SKColors.White.WithAlpha(part == 0 ? (byte)255 : part == 1 ? (byte)140 : (byte)56);
                    canvas.DrawLine(x, y - length * part / 3, x, y - length * (part + 1) / 3, paint);
                }
            }
            paint.Color = SKColors.White;
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 0.9f * Density;
            for (int i = 0; i < Ripples.Length; i++)
            {
                var radius = (i + 1.5f) * Density;
                float x = 64 + (i % 4) * 108, y = (i / 4) * 38;
                float cx = MathF.Ceiling(radius + 3), cy = MathF.Ceiling(radius * 0.30f + 3);
                Ripples[i] = new Sprite(SKRect.Create(x, y, 2 * cx, 2 * cy), cx, cy);
                canvas.DrawOval(x + cx, y + cy, radius, radius * 0.30f, paint);
            }
            paint.Style = SKPaintStyle.Fill;
            Droplet = new Sprite(SKRect.Create(0, 140, 12, 12), 6, 6);
            canvas.DrawCircle(6, 146, Density, paint);
            Image = surface.Snapshot();
        }
    }

    private readonly record struct Sprite(SKRect Source, float AnchorX, float AnchorY);

    private sealed class SpriteBatch(SKCanvas canvas, Color tint)
    {
        // A compositor thread may serve several panes. Only scratch arrays are shared, never a canvas or frame.
        private sealed class Buffers
        {
            public readonly SKRect[] Sources = new SKRect[128];
            public readonly SKRotationScaleMatrix[] Transforms = new SKRotationScaleMatrix[128];
            public readonly SKColor[] Colors = new SKColor[128];
        }

        [ThreadStatic] private static Buffers? s_buffers;
        private readonly Buffers _buffers = s_buffers ??= new Buffers();
        private readonly RainAtlas _atlas = RainAtlas.Shared;
        private readonly SKColor _color = new(tint.R, tint.G, tint.B);
        private int _count;

        public void Streak(int layer, Point head, double length, double wind, byte alpha)
        {
            var scale = length / Layers[layer].Length / RainAtlas.Density;
            Add(_atlas.Streaks[layer], head.X, head.Y, scale, -wind * scale, alpha);
        }

        public void Ripple(double x, double y, double radius, byte alpha)
        {
            var i = Math.Clamp((int)Math.Round(radius - 1.5), 0, _atlas.Ripples.Length - 1);
            Add(_atlas.Ripples[i], x, y, radius / (i + 1.5) / RainAtlas.Density, 0, alpha);
        }

        public void Droplet(double x, double y, double radius, byte alpha) =>
            Add(_atlas.Droplet, x, y, radius / RainAtlas.Density, 0, alpha);

        private void Add(Sprite sprite, double x, double y, double cos, double sin, byte alpha)
        {
            _buffers.Sources[_count] = sprite.Source;
            _buffers.Colors[_count] = _color.WithAlpha(alpha);
            _buffers.Transforms[_count] = new SKRotationScaleMatrix((float)cos, (float)sin,
                (float)(x - cos * sprite.AnchorX + sin * sprite.AnchorY),
                (float)(y - sin * sprite.AnchorX - cos * sprite.AnchorY));
            if (++_count == _buffers.Sources.Length) Flush();
        }

        public void Flush()
        {
            if (_count == 0) return;
            // DrawAtlas takes whole arrays. Empty source rectangles omit the unused tail of the last batch.
            Array.Clear(_buffers.Sources, _count, _buffers.Sources.Length - _count);
            canvas.DrawAtlas(_atlas.Image, _buffers.Sources, _buffers.Transforms, _buffers.Colors,
                SKBlendMode.Modulate, new SKSamplingOptions(SKFilterMode.Linear));
            _count = 0;
        }
    }
}
