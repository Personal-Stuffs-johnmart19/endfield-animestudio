#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenTK.GLControl;
using OpenTK.Mathematics;
using SkiaSharp;

namespace AnimeStudio.GUI.Viewer
{
    /// <summary>
    /// What the viewer shows for an item: a 3D scene or a 2D image. A character also lists the animations it can play;
    /// <see cref="LoadAnimation"/> converts the model with one of them (its scene is rebuilt from that model).
    /// </summary>
    internal sealed record ViewerContent(ViewerScene? Scene, ViewerTexture? Image)
    {
        public ViewerKind Kind { get; init; } = ViewerKind.Other;
        public IReadOnlyList<string> Animations { get; init; } = Array.Empty<string>();
        public Func<int, IImported?>? LoadAnimation { get; init; }
        /// <summary>The humanoid Avatar that turns muscle curves into bone rotations, for humanoid characters.</summary>
        public Avatar? Avatar { get; init; }
    }

    /// <summary>
    /// A standalone 2D/3D viewer. 3D: models (buildings, characters, effect meshes) with their hierarchy transforms and
    /// diffuse textures, orbit camera, wireframe, lighting and grid. 2D: textures, sprites and image files with zoom, pan and
    /// channel toggles. Lists the loaded assets it can show and opens image and OBJ files from disk.
    /// </summary>
    internal sealed class ModelViewerForm : Form
    {
        private static readonly ClassIDType[] ModelTypes = { ClassIDType.GameObject, ClassIDType.Animator };
        private static readonly (string Title, ClassIDType[] Types, ViewerKind? Kind)[] Kinds =
        {
            ("All", new[] { ClassIDType.GameObject, ClassIDType.Animator, ClassIDType.Mesh, ClassIDType.Texture2D, ClassIDType.Sprite }, null),
            ("Models (all)", ModelTypes, null),
            ("Characters", ModelTypes, ViewerKind.Character),
            ("Buildings", ModelTypes, ViewerKind.Building),
            ("Props", ModelTypes, ViewerKind.Prop),
            ("Effects", ModelTypes, ViewerKind.Effect),
            ("Weapons", ModelTypes, ViewerKind.Weapon),
            ("Environment", ModelTypes, ViewerKind.Environment),
            ("Meshes", new[] { ClassIDType.Mesh }, null),
            ("Textures", new[] { ClassIDType.Texture2D }, null),
            ("Sprites", new[] { ClassIDType.Sprite }, null),
        };

        private readonly IReadOnlyList<AssetItem> _assets;
        private readonly Func<AssetItem, ViewerContent?> _load;
        private readonly Func<AssetItem, ViewerKind> _classify;
        private readonly Dictionary<AssetItem, ViewerKind> _kinds = new();
        private readonly ToolStripComboBox _animation = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, ToolTipText = "Animation to play on the character" };
        private readonly ToolStripButton _play = new("Play") { CheckOnClick = true };
        private readonly TrackBar _timeline = new() { Dock = DockStyle.Bottom, Height = 32, Maximum = 1000, TickStyle = TickStyle.None, Visible = false };
        private readonly System.Windows.Forms.Timer _clock = new() { Interval = 16 };
        private ViewerContent? _content;
        private ViewerAnimator? _animator;
        private DateTime _started;
        private float _time;
        private readonly TextBox _filter = new() { Dock = DockStyle.Top, PlaceholderText = "Filter by name or container" };
        private readonly ComboBox _kind = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, VirtualMode = true };
        private readonly Button _openFile = new() { Text = "Open file…", Dock = DockStyle.Bottom, Height = 30 };
        private readonly GLControl _gl;
        private readonly ImageView _image = new() { Dock = DockStyle.Fill, Visible = false };
        private readonly ToolStrip _tools = new() { GripStyle = ToolStripGripStyle.Hidden };
        private readonly ToolStripButton _fit = new("Fit (F)");
        private readonly ToolStripButton _actual = new("1:1");
        private readonly ToolStripButton _wireframe = new("Wireframe") { CheckOnClick = true };
        private readonly ToolStripButton _textures = new("Textures") { CheckOnClick = true, Checked = true };
        private readonly ToolStripButton _lighting = new("Lighting") { CheckOnClick = true, Checked = true };
        private readonly ToolStripButton _grid = new("Grid") { CheckOnClick = true, Checked = true };
        private readonly ToolStripButton[] _channels =
        {
            new("R") { CheckOnClick = true, Checked = true }, new("G") { CheckOnClick = true, Checked = true },
            new("B") { CheckOnClick = true, Checked = true }, new("A") { CheckOnClick = true, Checked = true },
        };
        private readonly ToolStripButton _save = new("Save image…");
        private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private ViewerRenderer? _renderer;
        private List<AssetItem> _shown = new();
        private ViewerScene? _scene;
        private string _summary = "Choose a model, mesh, texture or sprite, or open an image or OBJ file.";
        private Point _mouse;
        private MouseButtons _button;

        public ModelViewerForm(IReadOnlyList<AssetItem> assets, Func<AssetItem, ViewerContent?> load, Func<AssetItem, ViewerKind>? classify = null)
        {
            _assets = assets;
            _load = load;
            _classify = classify ?? (item => ViewerCatalog.Classify(item.Text, item.Container, item.Type == ClassIDType.Animator));
            Text = "Model viewer";
            Size = new Size(1280, 800);
            MinimumSize = new Size(800, 500);
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;

            _gl = new GLControl
            {
                Dock = DockStyle.Fill,
                API = OpenTK.Windowing.Common.ContextAPI.OpenGL,
                APIVersion = new Version(3, 3, 0, 0),
                Profile = OpenTK.Windowing.Common.ContextProfile.Core,
                Flags = OpenTK.Windowing.Common.ContextFlags.Default,
            };

            _list.Columns.Add("Name", 230);
            _list.Columns.Add("Type", 90);
            _list.Columns.Add("Kind", 80);
            _list.Columns.Add("Container", 260);
            _kind.Items.AddRange(Kinds.Select(k => (object)k.Title).ToArray());
            _kind.SelectedIndex = 0;
            var left = new Panel { Dock = DockStyle.Fill };
            left.Controls.Add(_list);
            left.Controls.Add(_openFile);
            left.Controls.Add(_filter);
            left.Controls.Add(_kind);

            _tools.Items.AddRange(new ToolStripItem[] { _fit, _actual, new ToolStripSeparator(), _wireframe, _textures, _lighting, _grid, new ToolStripSeparator() });
            _tools.Items.AddRange(_channels);
            _tools.Items.AddRange(new ToolStripItem[] { new ToolStripSeparator(), _save, new ToolStripSeparator(), new ToolStripLabel("Animation"), _animation, _play });
            var view = new Panel { Dock = DockStyle.Fill };
            view.Controls.Add(_gl);
            view.Controls.Add(_image);
            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(view);
            right.Controls.Add(_tools);
            right.Controls.Add(_timeline);
            right.Controls.Add(_status);

            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 360, FixedPanel = FixedPanel.Panel1 };
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(right);
            Controls.Add(split);

            _list.RetrieveVirtualItem += (_, e) =>
            {
                var item = _shown[e.ItemIndex];
                e.Item = new ListViewItem(new[] { item.Text, item.Type.ToString(), ModelTypes.Contains(item.Type) ? KindOf(item).ToString() : "", item.Container });
            };
            _list.SelectedIndexChanged += (_, _) =>
            {
                if (_list.SelectedIndices.Count == 1)
                    ShowAsset(_shown[_list.SelectedIndices[0]]);
            };
            _filter.TextChanged += (_, _) => Refill();
            _kind.SelectedIndexChanged += (_, _) => Refill();
            _openFile.Click += (_, _) => OpenFile();
            _fit.Click += (_, _) => Fit();
            _actual.Click += (_, _) => _image.ActualSize();
            foreach (var toggle in new[] { _wireframe, _textures, _lighting, _grid })
                toggle.CheckedChanged += (_, _) => ApplyToggles();
            foreach (var channel in _channels)
                channel.CheckedChanged += (_, _) => _image.SetChannels(_channels[0].Checked, _channels[1].Checked, _channels[2].Checked, _channels[3].Checked);
            _save.Click += (_, _) => SaveImage();
            _animation.SelectedIndexChanged += (_, _) => SelectAnimation(_animation.SelectedIndex - 1);
            _play.CheckedChanged += (_, _) =>
            {
                _started = DateTime.UtcNow - TimeSpan.FromSeconds(_time);
                _clock.Enabled = _play.Checked && _animator != null;
                _play.Text = _play.Checked ? "Pause" : "Play";
            };
            _clock.Tick += (_, _) => Pose((float)(DateTime.UtcNow - _started).TotalSeconds);
            _timeline.Scroll += (_, _) =>
            {
                if (_animator != null)
                    Pose(_timeline.Value / 1000f * _animator.Duration);
            };
            _image.PixelChanged += pixel => _status.Text = pixel == null ? _summary : _summary + "    " + pixel;

            _gl.Load += (_, _) =>
            {
                _gl.MakeCurrent();
                _renderer = new ViewerRenderer();
                _renderer.Initialize();
                GpuName = $"{OpenTK.Graphics.OpenGL.GL.GetString(OpenTK.Graphics.OpenGL.StringName.Renderer)} (OpenGL {OpenTK.Graphics.OpenGL.GL.GetString(OpenTK.Graphics.OpenGL.StringName.Version)})";
                ApplyToggles();
                if (_scene != null)
                    _renderer.Load(_scene);
            };
            _gl.Paint += (_, _) => RenderNow();
            _gl.Resize += (_, _) => _gl.Invalidate();
            _gl.MouseDown += (_, e) => { _mouse = e.Location; _button = e.Button; _gl.Focus(); };
            _gl.MouseUp += (_, _) => _button = MouseButtons.None;
            _gl.MouseMove += (_, e) => Orbit(e);
            _gl.MouseWheel += (_, e) =>
            {
                if (_renderer == null)
                    return;
                _renderer.Distance *= e.Delta > 0 ? 0.88f : 1 / 0.88f;
                _gl.Invalidate();
            };
            KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.F && !_filter.Focused)
                    Fit();
            };
            FormClosed += (_, _) =>
            {
                _clock.Stop();
                _clock.Dispose();
                if (_renderer != null && !_gl.IsDisposed)
                {
                    _gl.MakeCurrent();
                    _renderer.Dispose();
                }
            };

            Refill();
            UpdateMode(threeD: true);
            _status.Text = _summary;
        }

        private void Refill()
        {
            var (_, types, kind) = Kinds[Math.Max(0, _kind.SelectedIndex)];
            var filter = _filter.Text.Trim();
            _shown = _assets.Where(a => types.Contains(a.Type) && (a.Type != ClassIDType.GameObject || a.Asset is GameObject g && g.HasModel()) &&
                    (kind == null || KindOf(a) == kind) &&
                    (filter.Length == 0 || a.Text.Contains(filter, StringComparison.OrdinalIgnoreCase) || a.Container.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            _list.VirtualListSize = _shown.Count;
            _list.Invalidate();
        }

        private ViewerKind KindOf(AssetItem item)
        {
            if (!_kinds.TryGetValue(item, out var kind))
                _kinds[item] = kind = _classify(item);
            return kind;
        }

        /// <summary>Shows a loaded asset (used by the list and by "Open in viewer").</summary>
        public void ShowAsset(AssetItem item)
        {
            _status.Text = $"Loading {item.Text}…";
            PendingLoad = RunInBackground(() => _load(item), content =>
            {
                if (content == null)
                    _status.Text = $"{item.Text} cannot be shown.";
                else
                    Display(content);
            }, error => _status.Text = $"{item.Text}: {error.Message}");
        }

        public void Display(ViewerContent content)
        {
            _content = content;
            StopAnimation();
            _animation.Items.Clear();
            _animation.Items.Add(content.Animations.Count == 0 ? "(no animations)" : $"(bind pose) · {content.Animations.Count} animations");
            foreach (var name in content.Animations)
                _animation.Items.Add(name);
            _animation.SelectedIndex = 0;
            _animation.Enabled = content.Animations.Count > 0;
            _play.Enabled = false;
            if (content.Image != null)
            {
                UpdateMode(threeD: false);
                _image.Show(content.Image);
                _summary = $"{content.Image.Name}    {content.Image.Width} x {content.Image.Height}";
            }
            else if (content.Scene != null)
            {
                UpdateMode(threeD: true);
                _scene = content.Scene;
                if (_renderer != null)
                {
                    _gl.MakeCurrent();
                    _renderer.Load(_scene);
                }
                if (_scene.Meshes.Count == 0)
                    _scene.Notes.Insert(0, "no meshes in the loaded bundles (load the bundles that hold its meshes, or enable dependency resolution)");
                _summary = $"{_scene.Name} ({content.Kind})    {_scene.Meshes.Count} meshes, {_scene.VertexCount:N0} vertices, {_scene.TriangleCount:N0} triangles, {_scene.Textures.Count} textures" +
                    (_scene.Notes.Count > 0 ? "    " + string.Join("; ", _scene.Notes) : "") +
                    "    Left drag: rotate · Right drag: pan · Wheel: zoom · F: fit" + (GpuName.Length > 0 ? "    GPU: " + GpuName : "");
                _gl.Invalidate();
            }
            _status.Text = _summary;
        }

        private void StopAnimation()
        {
            _clock.Stop();
            _play.Checked = false;
            _animator = null;
            _time = 0;
            _timeline.Visible = false;
        }

        /// <summary>Converts the model with the chosen animation, shows its scene and poses it at the start.</summary>
        private void SelectAnimation(int index)
        {
            if (_content?.LoadAnimation == null || index < 0 || index >= _content.Animations.Count)
            {
                if (_animator != null && _content?.Scene != null)
                {
                    StopAnimation();
                    LoadScene(_content.Scene);
                }
                return;
            }
            var content = _content;
            var clip = content.Animations[index];
            _status.Text = $"Loading {clip}…";
            PendingLoad = RunInBackground<(ViewerScene scene, ViewerAnimator animator)?>(() =>
            {
                // Converting the clip and building its scene happen off the UI thread.
                var model = content.LoadAnimation(index);
                if (model?.AnimationList is not { Count: > 0 } animations)
                    return null;
                var scene = ViewerScene.FromImported(content.Scene?.Name ?? "model", model);
                var humanoid = content.Avatar?.m_Avatar?.m_Human?.m_HumanBoneIndex is { Length: > 0 } ? new ViewerHumanoid(content.Avatar) : null;
                return (scene, animator: new ViewerAnimator(model, scene, animations[0], humanoid));
            }, result =>
            {
                if (!ReferenceEquals(content, _content))
                    return;
                if (result is not { } loaded)
                {
                    _status.Text = $"{clip} has no tracks for this model.";
                    return;
                }
                StopAnimation();
                _animator = loaded.animator;
                ShowAnimated(loaded.scene);
            }, error => _status.Text = $"{clip}: {error.Message}");
        }

        /// <summary>The background load in flight (the model or clip being converted), for tests that wait on it.</summary>
        internal Task PendingLoad { get; private set; } = Task.CompletedTask;
        private readonly SemaphoreSlim _loadGate = new(1, 1);
        private int _loadGeneration;

        /// <summary>
        /// Runs asset loading off the UI thread, one load at a time (asset readers are not thread-safe), and hands the
        /// result to the UI thread unless a newer load was started meanwhile.
        /// </summary>
        private async Task RunInBackground<T>(Func<T> work, Action<T> done, Action<Exception> failed)
        {
            var generation = ++_loadGeneration;
            Cursor = Cursors.AppStarting;
            T result;
            try
            {
                await _loadGate.WaitAsync();
                try
                {
                    if (generation != _loadGeneration)
                        return;
                    result = await Task.Run(work);
                }
                finally
                {
                    _loadGate.Release();
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException or NotSupportedException or IndexOutOfRangeException or ArgumentException or KeyNotFoundException)
            {
                if (generation == _loadGeneration && !IsDisposed)
                    failed(e);
                return;
            }
            finally
            {
                if (generation == _loadGeneration && !IsDisposed)
                    Cursor = Cursors.Default;
            }
            if (generation == _loadGeneration && !IsDisposed)
                done(result);
        }

        /// <summary>Shows the animated scene, poses it at the start and starts playback.</summary>
        private void ShowAnimated(ViewerScene scene)
        {
            if (_animator == null)
                return;
            LoadScene(scene);
            _timeline.Visible = true;
            _play.Enabled = true;
            Pose(0);
            _status.Text = $"{_animator.Name}: {_animator.Duration:0.00} s, {_animator.AnimatedFrames} animated bones, {_animator.HumanBones} humanoid bones, {_animator.SkinnedMeshes} skinned meshes    {_summary}";
            _play.Checked = true;
        }

        private void LoadScene(ViewerScene scene)
        {
            _scene = scene;
            if (_renderer == null)
                return;
            _gl.MakeCurrent();
            var target = _renderer.Target;
            var distance = _renderer.Distance;
            _renderer.Load(scene);
            if (_animator != null)
            {
                // Keep the camera where the bind pose framed it.
                _renderer.Target = target;
                _renderer.Distance = distance;
            }
            _gl.Invalidate();
        }

        /// <summary>Poses the animated scene at a time and redraws.</summary>
        public void Pose(float time)
        {
            if (_animator == null || _scene == null)
                return;
            _time = _animator.Duration > 0 ? time % _animator.Duration : 0;
            _animator.Apply(_time);
            if (_renderer != null)
            {
                _gl.MakeCurrent();
                foreach (var mesh in _scene.Meshes)
                    _renderer.UpdateVertices(mesh);
            }
            if (_animator.Duration > 0)
                _timeline.Value = Math.Clamp((int)(_time / _animator.Duration * 1000), 0, 1000);
            _gl.Invalidate();
        }

        /// <summary>The GL renderer and version in use (the GPU drawing the view).</summary>
        internal string GpuName { get; private set; } = "";

        /// <summary>Average milliseconds to draw and present one frame, waiting for the GPU (for tests).</summary>
        internal double MeasureDraw(int frames)
        {
            if (_renderer == null)
                return 0;
            _gl.MakeCurrent();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < frames; i++)
            {
                RenderNow();
                OpenTK.Graphics.OpenGL.GL.Finish();
            }
            return clock.Elapsed.TotalMilliseconds / Math.Max(1, frames);
        }

        /// <summary>Renders a close-up of the top of the model (the head of a character), from the given yaw, for checks.</summary>
        internal ViewerTexture? CaptureHead(float yaw)
        {
            if (_renderer == null || _scene?.Bounds() is not { } bounds)
                return null;
            var (min, max) = bounds;
            var (target, distance, oldYaw, pitch) = (_renderer.Target, _renderer.Distance, _renderer.Yaw, _renderer.Pitch);
            var height = max.Y - min.Y;
            _renderer.Target = new OpenTK.Mathematics.Vector3((min.X + max.X) / 2, max.Y - height * 0.1f, (min.Z + max.Z) / 2);
            _renderer.Distance = height * 0.22f;
            (_renderer.Yaw, _renderer.Pitch) = (yaw, 0.05f);
            var view = CaptureView();
            (_renderer.Target, _renderer.Distance, _renderer.Yaw, _renderer.Pitch) = (target, distance, oldYaw, pitch);
            return view;
        }

        /// <summary>The animator playing now (for tests).</summary>
        internal ViewerAnimator? Animator => _animator;

        /// <summary>Chooses an animation by its index in the content's list (for tests and automation).</summary>
        internal void PlayAnimation(int index)
        {
            _animation.SelectedIndex = index + 1;
            WaitForLoad();
        }

        /// <summary>Keeps the UI responsive until the background load finishes (for tests and automation).</summary>
        internal void WaitForLoad()
        {
            while (!PendingLoad.IsCompleted)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Application.DoEvents();
        }

        private void UpdateMode(bool threeD)
        {
            _gl.Visible = threeD;
            _image.Visible = !threeD;
            foreach (var item in new ToolStripItem[] { _wireframe, _textures, _lighting, _grid })
                item.Enabled = threeD;
            _actual.Enabled = !threeD;
            foreach (var channel in _channels)
                channel.Enabled = !threeD;
        }

        private void ApplyToggles()
        {
            if (_renderer == null)
                return;
            _renderer.Wireframe = _wireframe.Checked;
            _renderer.Textures = _textures.Checked;
            _renderer.Lighting = _lighting.Checked;
            _renderer.Grid = _grid.Checked;
            _gl.Invalidate();
        }

        private void Fit()
        {
            if (_image.Visible)
                _image.Fit();
            else if (_renderer != null)
            {
                _gl.MakeCurrent();
                _renderer.Frame();
                _gl.Invalidate();
            }
        }

        private void Orbit(MouseEventArgs e)
        {
            if (_renderer == null || _button == MouseButtons.None)
                return;
            var dx = e.X - _mouse.X;
            var dy = e.Y - _mouse.Y;
            _mouse = e.Location;
            if (_button == MouseButtons.Left)
            {
                _renderer.Yaw -= dx * 0.01f;
                _renderer.Pitch = Math.Clamp(_renderer.Pitch + dy * 0.01f, -1.55f, 1.55f);
            }
            else
            {
                // Pan in the view plane, scaled to the distance so the scene follows the cursor.
                var view = _renderer.View();
                var right = new OpenTK.Mathematics.Vector3(view.M11, view.M21, view.M31);
                var up = new OpenTK.Mathematics.Vector3(view.M12, view.M22, view.M32);
                var scale = _renderer.Distance * 0.0015f;
                _renderer.Target += (-dx * right + dy * up) * scale;
            }
            _gl.Invalidate();
        }

        private void RenderNow()
        {
            if (_renderer == null)
                return;
            _gl.MakeCurrent();
            _renderer.Render(_gl.ClientSize.Width, _gl.ClientSize.Height);
            _gl.SwapBuffers();
        }

        /// <summary>The current 3D view as an RGBA image (rendered off the back buffer), or null before GL is ready.</summary>
        public ViewerTexture? CaptureView()
        {
            if (_renderer == null || !_gl.Visible)
                return _image.Image;
            _gl.MakeCurrent();
            _renderer.Render(_gl.ClientSize.Width, _gl.ClientSize.Height);
            var pixels = ViewerRenderer.ReadPixels(_gl.ClientSize.Width, _gl.ClientSize.Height);
            return new ViewerTexture("view", _gl.ClientSize.Width, _gl.ClientSize.Height, pixels);
        }

        private void SaveImage()
        {
            var image = CaptureView();
            if (image == null)
                return;
            using var dialog = new SaveFileDialog { Filter = "PNG image (*.png)|*.png", FileName = Path.GetFileNameWithoutExtension(image.Name) + ".png" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            System.Runtime.InteropServices.Marshal.Copy(image.Rgba, 0, bitmap.GetPixels(), image.Rgba.Length);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(dialog.FileName, data.ToArray());
            _status.Text = "Saved " + dialog.FileName;
        }

        private void OpenFile()
        {
            using var dialog = new OpenFileDialog { Filter = "Images and OBJ meshes|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tga;*.obj|All files|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                Display(Path.GetExtension(dialog.FileName).Equals(".obj", StringComparison.OrdinalIgnoreCase)
                    ? new ViewerContent(ViewerScene.FromObj(dialog.FileName), null)
                    : new ViewerContent(null, ViewerScene.Decode(Path.GetFileName(dialog.FileName), File.ReadAllBytes(dialog.FileName))
                        ?? throw new InvalidDataException("The image format is not supported.")));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
            {
                _status.Text = e.Message;
            }
        }
    }
}
