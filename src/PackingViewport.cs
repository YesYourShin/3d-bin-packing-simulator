using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace BinPacking
{
    internal sealed class PackingViewport : Border
    {
        private readonly Viewport3D viewport = new Viewport3D();
        private readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = 40 };
        private readonly Model3DGroup guideModels = new Model3DGroup();
        private readonly Model3DGroup itemModels = new Model3DGroup();
        private readonly Dictionary<GeometryModel3D, List<Placement>> meshItems =
            new Dictionary<GeometryModel3D, List<Placement>>();
        private Point mouseDown, previous;
        private bool dragging;
        private double azimuth, elevation, zoom;
        private PackedBox box;
        private Size3 visibleSize;
        public event Action<Placement> ItemClicked;

        private static readonly Color[] Palette =
        {
            Color.FromRgb(64, 185, 172), Color.FromRgb(237, 161, 84), Color.FromRgb(117, 158, 238),
            Color.FromRgb(226, 116, 134), Color.FromRgb(170, 151, 221), Color.FromRgb(169, 195, 106),
            Color.FromRgb(104, 181, 216), Color.FromRgb(234, 194, 97), Color.FromRgb(183, 153, 130),
            Color.FromRgb(111, 206, 160), Color.FromRgb(218, 135, 190), Color.FromRgb(122, 143, 177)
        };

        public static Color ItemColor(int index) => Palette[index % Palette.Length];

        public PackingViewport()
        {
            Background = new SolidColorBrush(Color.FromRgb(17, 27, 40));
            ClipToBounds = true;
            viewport.Camera = camera;
            AddSceneLayers();
            Child = viewport;
            Cursor = Cursors.Hand;
            SizeChanged += (sender, args) => MoveCamera();
            MouseLeftButtonDown += (sender, args) =>
            {
                if (!dragging) Pick(args.GetPosition(viewport));
                args.Handled = true;
            };
            MouseRightButtonDown += (sender, args) =>
            {
                mouseDown = previous = args.GetPosition(this);
                dragging = CaptureMouse();
                if (dragging) Cursor = Cursors.SizeAll;
                args.Handled = true;
            };
            MouseMove += (sender, args) =>
            {
                if (!dragging) return;
                var point = args.GetPosition(this);
                var delta = point - previous;
                if ((point - mouseDown).Length < 3 && previous == mouseDown) return;
                azimuth -= delta.X * 0.010;
                elevation = Math.Max(-1.47, Math.Min(1.47, elevation + delta.Y * 0.010));
                previous = point;
                MoveCamera();
            };
            MouseRightButtonUp += (sender, args) =>
            {
                if (!dragging) return;
                ReleaseMouseCapture();
                args.Handled = true;
            };
            LostMouseCapture += (sender, args) =>
            {
                dragging = false;
                Cursor = Cursors.Hand;
            };
            MouseWheel += (sender, args) =>
            {
                zoom = Math.Max(0.28, Math.Min(2.4, zoom * Math.Pow(0.87, args.Delta / 120.0)));
                MoveCamera();
                args.Handled = true;
            };
            ResetCamera();
            SetBox(null);
        }

        private void AddSceneLayers()
        {
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(168, 168, 168)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(112, 112, 112), new Vector3D(-1, -2, -1)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(52, 59, 75), new Vector3D(1, -0.2, 1)));
            viewport.Children.Add(new ModelVisual3D { Content = lights });
            viewport.Children.Add(new ModelVisual3D { Content = guideModels });
            viewport.Children.Add(new ModelVisual3D { Content = itemModels });
        }

        public void ResetCamera()
        {
            azimuth = 0.74;
            elevation = 0.47;
            zoom = 1;
            MoveCamera();
        }

        public void TopView()
        {
            azimuth = 0;
            elevation = 1.54;
            zoom = 1;
            MoveCamera();
        }

        private void MoveCamera()
        {
            var aspect = ActualHeight > 0 ? Math.Max(0.1, ActualWidth / ActualHeight) : 1.35;
            var target = new Point3D(0, 0, 0);
            var outward = new Vector3D(Math.Sin(azimuth) * Math.Cos(elevation),
                Math.Sin(elevation), Math.Cos(azimuth) * Math.Cos(elevation));
            var right = Vector3D.CrossProduct(new Vector3D(0, 1, 0), outward);
            right.Normalize();
            var up = Vector3D.CrossProduct(outward, right);
            var horizontalLimit = Math.Tan(camera.FieldOfView * Math.PI / 360) * 0.84;
            var verticalLimit = horizontalLimit / aspect;
            var size = visibleSize.Longest > 0 ? visibleSize : new Size3(4800, 3500, 3100);
            var factor = 7.6 / size.Longest;
            var width = size.X * factor;
            var depth = size.Y * factor;
            var height = size.Z * factor;
            var distance = 0.0;
            foreach (var corner in Corners(new Point3D(-width / 2, -height / 2, -depth / 2), width, height, depth))
            {
                var point = (Vector3D)corner;
                var horizontal = Math.Abs(Vector3D.DotProduct(point, right)) / horizontalLimit;
                var vertical = Math.Abs(Vector3D.DotProduct(point, up)) / verticalLimit;
                distance = Math.Max(distance, Vector3D.DotProduct(point, outward) + Math.Max(horizontal, vertical));
            }
            var offset = outward * (distance * zoom);
            camera.Position = target + offset;
            camera.LookDirection = -offset;
            camera.UpDirection = new Vector3D(0, 1, 0);
            camera.NearPlaneDistance = 0.08;
        }

        public void SetBox(PackedBox selected)
        {
            box = selected;
            guideModels.Children.Clear();
            var outer = box?.Type.Outer ?? new Size3(4800, 3500, 3100);
            visibleSize = outer;
            var factor = 7.6 / outer.Longest;
            var width = outer.X * factor;
            var depth = outer.Y * factor;
            var height = outer.Z * factor;
            var floor = -height / 2;
            var grid = new MeshGeometry3D();
            for (var i = -8; i <= 8; i++)
            {
                var shift = i * 0.58;
                AddBeam(grid, new Point3D(shift, floor - 0.14, -4.64), new Point3D(shift, floor - 0.14, 4.64), 0.010);
                AddBeam(grid, new Point3D(-4.64, floor - 0.14, shift), new Point3D(4.64, floor - 0.14, shift), 0.010);
            }
            guideModels.Children.Add(CreateModel(grid, Color.FromRgb(48, 63, 83)));

            if (box != null)
            {
                var wall = box.Type.Wall * factor;
                if (wall > 0)
                {
                    var inner = box.Type.Inner;
                    var innerMesh = new MeshGeometry3D();
                    AddWireBox(innerMesh, new Point3D(-width / 2 + wall, floor + wall, -depth / 2 + wall),
                        inner.X * factor, inner.Z * factor, inner.Y * factor, 0.012);
                    guideModels.Children.Add(CreateModel(innerMesh, Color.FromRgb(116, 181, 173)));
                }
            }

            var lines = new MeshGeometry3D();
            AddWireBox(lines, new Point3D(-width / 2, floor, -depth / 2), width, height, depth, 0.024);
            guideModels.Children.Add(CreateModel(lines, Color.FromRgb(133, 157, 183)));
            MoveCamera();
        }

        public void SetVisibleRange(int offset, int count)
        {
            itemModels.Children.Clear();
            meshItems.Clear();
            if (box == null) return;
            var factor = 7.6 / box.Type.Outer.Longest;
            var outer = box.Type.Outer;
            var wall = box.Type.Wall;
            var meshes = new Dictionary<int, MeshGeometry3D>();
            var placements = new Dictionary<int, List<Placement>>();
            for (var i = offset; i < Math.Min(offset + count, box.Items.Count); i++)
            {
                var item = box.Items[i];
                var key = item.Item.Index;
                if (!meshes.TryGetValue(key, out var mesh))
                {
                    mesh = new MeshGeometry3D();
                    meshes.Add(key, mesh);
                    placements.Add(key, new List<Placement>());
                }

                var bounds = item.Bounds;
                var gap = Math.Min(0.028, Math.Min(bounds.Size.X, Math.Min(bounds.Size.Y, bounds.Size.Z)) * factor * 0.06);
                var start = new Point3D((wall + bounds.X - outer.X / 2.0) * factor + gap / 2,
                    (wall + bounds.Z - outer.Z / 2.0) * factor + gap / 2,
                    (wall + bounds.Y - outer.Y / 2.0) * factor + gap / 2);
                AddBox(mesh, start, bounds.Size.X * factor - gap, bounds.Size.Z * factor - gap, bounds.Size.Y * factor - gap);
                placements[key].Add(item);
            }

            foreach (var entry in meshes)
            {
                var model = CreateModel(entry.Value, ItemColor(entry.Key));
                meshItems.Add(model, placements[entry.Key]);
                itemModels.Children.Add(model);
            }
        }

        private void Pick(Point point)
        {
            Placement picked = null;
            var nearest = double.PositiveInfinity;
            VisualTreeHelper.HitTest(viewport, null, result =>
            {
                if (result is RayMeshGeometry3DHitTestResult hit && hit.ModelHit is GeometryModel3D model &&
                    hit.DistanceToRayOrigin < nearest && meshItems.TryGetValue(model, out var items))
                {
                    nearest = hit.DistanceToRayOrigin;
                    picked = items[hit.VertexIndex1 / 24];
                }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(point));
            ItemClicked?.Invoke(picked);
        }

        private static GeometryModel3D CreateModel(MeshGeometry3D mesh, Color color)
        {
            mesh.Freeze();
            var material = new DiffuseMaterial(new SolidColorBrush(color));
            material.Freeze();
            var model = new GeometryModel3D(mesh, material) { BackMaterial = material };
            model.Freeze();
            return model;
        }

        private static void AddWireBox(MeshGeometry3D mesh, Point3D start, double width, double height, double depth, double thickness)
        {
            var p = Corners(start, width, height, depth);
            for (var i = 0; i < 4; i++)
            {
                AddBeam(mesh, p[i], p[(i + 1) % 4], thickness);
                AddBeam(mesh, p[i + 4], p[(i + 1) % 4 + 4], thickness);
                AddBeam(mesh, p[i], p[i + 4], thickness);
            }
        }

        private static void AddBeam(MeshGeometry3D mesh, Point3D start, Point3D end, double width)
        {
            var half = width / 2;
            AddBox(mesh, new Point3D(Math.Min(start.X, end.X) - half, Math.Min(start.Y, end.Y) - half,
                Math.Min(start.Z, end.Z) - half), Math.Abs(end.X - start.X) + width, Math.Abs(end.Y - start.Y) + width,
                Math.Abs(end.Z - start.Z) + width);
        }

        private static Point3D[] Corners(Point3D start, double width, double height, double depth) => new[]
        {
            start, start + new Vector3D(width, 0, 0), start + new Vector3D(width, 0, depth),
            start + new Vector3D(0, 0, depth), start + new Vector3D(0, height, 0),
            start + new Vector3D(width, height, 0), start + new Vector3D(width, height, depth),
            start + new Vector3D(0, height, depth)
        };

        private static void AddBox(MeshGeometry3D mesh, Point3D start, double width, double height, double depth)
        {
            var p = Corners(start, width, height, depth);
            AddFace(mesh, p[0], p[1], p[2], p[3], new Vector3D(0, -1, 0));
            AddFace(mesh, p[4], p[7], p[6], p[5], new Vector3D(0, 1, 0));
            AddFace(mesh, p[0], p[4], p[5], p[1], new Vector3D(0, 0, -1));
            AddFace(mesh, p[3], p[2], p[6], p[7], new Vector3D(0, 0, 1));
            AddFace(mesh, p[0], p[3], p[7], p[4], new Vector3D(-1, 0, 0));
            AddFace(mesh, p[1], p[5], p[6], p[2], new Vector3D(1, 0, 0));
        }

        private static void AddFace(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d, Vector3D normal)
        {
            var index = mesh.Positions.Count;
            mesh.Positions.Add(a); mesh.Positions.Add(b); mesh.Positions.Add(c); mesh.Positions.Add(d);
            for (var i = 0; i < 4; i++) mesh.Normals.Add(normal);
            mesh.TriangleIndices.Add(index); mesh.TriangleIndices.Add(index + 1); mesh.TriangleIndices.Add(index + 2);
            mesh.TriangleIndices.Add(index); mesh.TriangleIndices.Add(index + 2); mesh.TriangleIndices.Add(index + 3);
        }
    }
}
