#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace AnimeStudio.GUI.Viewer
{
    /// <summary>
    /// A 2D image view: wheel zoom around the cursor, drag to pan, fit or 1:1, R/G/B/A channel toggles (a single channel shows
    /// as grayscale) over a checkerboard, and the pixel under the cursor.
    /// </summary>
    internal sealed class ImageView : Control
    {
        private ViewerTexture? _image;
        private Bitmap? _display;
        private float _zoom = 1;
        private PointF _offset;
        private Point _dragStart;
        private PointF _dragOffset;
        private bool _dragging;
        private bool _red = true, _green = true, _blue = true, _alpha = true;

        /// <summary>Raised with the pixel under the cursor (x, y and its RGBA), or null outside the image.</summary>
        public event Action<string?>? PixelChanged;

        public ImageView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = System.Drawing.Color.FromArgb(43, 46, 51);
        }

        public ViewerTexture? Image => _image;
        public float Zoom => _zoom;

        public void Show(ViewerTexture image)
        {
            _image = image;
            Rebuild();
            Fit();
        }

        public void SetChannels(bool red, bool green, bool blue, bool alpha)
        {
            (_red, _green, _blue, _alpha) = (red, green, blue, alpha);
            Rebuild();
            Invalidate();
        }

        public void Fit()
        {
            if (_image == null)
                return;
            _zoom = Math.Min(1f * Math.Max(1, ClientSize.Width - 20) / _image.Width, 1f * Math.Max(1, ClientSize.Height - 20) / _image.Height);
            _zoom = Math.Clamp(_zoom, 0.01f, 64f);
            Center();
        }

        public void ActualSize()
        {
            _zoom = 1;
            Center();
        }

        private void Center()
        {
            if (_image == null)
                return;
            _offset = new PointF((ClientSize.Width - _image.Width * _zoom) / 2, (ClientSize.Height - _image.Height * _zoom) / 2);
            Invalidate();
        }

        /// <summary>The image as a GDI bitmap with the selected channels (one colour channel alone shows as grayscale).</summary>
        private void Rebuild()
        {
            _display?.Dispose();
            _display = null;
            if (_image == null)
                return;
            var bitmap = new Bitmap(_image.Width, _image.Height, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, _image.Width, _image.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var bgra = new byte[_image.Rgba.Length];
            var single = (_red ? 1 : 0) + (_green ? 1 : 0) + (_blue ? 1 : 0) == 1;
            for (var i = 0; i < bgra.Length; i += 4)
            {
                byte r = _image.Rgba[i], g = _image.Rgba[i + 1], b = _image.Rgba[i + 2], a = _image.Rgba[i + 3];
                if (single)
                {
                    var v = _red ? r : _green ? g : b;
                    (r, g, b) = (v, v, v);
                }
                else if (!_red && !_green && !_blue && _alpha)
                {
                    (r, g, b, a) = (a, a, a, 255);
                }
                else
                {
                    r = _red ? r : (byte)0;
                    g = _green ? g : (byte)0;
                    b = _blue ? b : (byte)0;
                }
                bgra[i] = b;
                bgra[i + 1] = g;
                bgra[i + 2] = r;
                bgra[i + 3] = _alpha ? a : (byte)255;
            }
            System.Runtime.InteropServices.Marshal.Copy(bgra, 0, data.Scan0, bgra.Length);
            bitmap.UnlockBits(data);
            _display = bitmap;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_display == null || _image == null)
                return;
            var target = new RectangleF(_offset.X, _offset.Y, _image.Width * _zoom, _image.Height * _zoom);
            // Checkerboard behind transparent pixels.
            using (var light = new SolidBrush(System.Drawing.Color.FromArgb(200, 200, 200)))
            using (var dark = new SolidBrush(System.Drawing.Color.FromArgb(150, 150, 150)))
            {
                e.Graphics.SetClip(target);
                const int cell = 12;
                for (var y = (int)target.Top; y < target.Bottom; y += cell)
                    for (var x = (int)target.Left; x < target.Right; x += cell)
                        e.Graphics.FillRectangle((((x - (int)target.Left) / cell + (y - (int)target.Top) / cell) & 1) == 0 ? light : dark, x, y, cell, cell);
                e.Graphics.ResetClip();
            }
            e.Graphics.InterpolationMode = _zoom >= 2 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(_display, target);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_image == null)
                return;
            var before = new PointF((e.X - _offset.X) / _zoom, (e.Y - _offset.Y) / _zoom);
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2f : 1 / 1.2f), 0.01f, 64f);
            _offset = new PointF(e.X - before.X * _zoom, e.Y - before.Y * _zoom);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            _dragging = true;
            _dragStart = e.Location;
            _dragOffset = _offset;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                _offset = new PointF(_dragOffset.X + e.X - _dragStart.X, _dragOffset.Y + e.Y - _dragStart.Y);
                Invalidate();
            }
            if (_image == null)
                return;
            var x = (int)Math.Floor((e.X - _offset.X) / _zoom);
            var y = (int)Math.Floor((e.Y - _offset.Y) / _zoom);
            if (x < 0 || y < 0 || x >= _image.Width || y >= _image.Height)
            {
                PixelChanged?.Invoke(null);
                return;
            }
            var i = (y * _image.Width + x) * 4;
            PixelChanged?.Invoke($"({x}, {y})  R {_image.Rgba[i]}  G {_image.Rgba[i + 1]}  B {_image.Rgba[i + 2]}  A {_image.Rgba[i + 3]}");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _display?.Dispose();
            base.Dispose(disposing);
        }
    }
}
