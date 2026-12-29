using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

public static class NonSequentialDisplayGeometry
{
    public static Vector3D[][] LocalFaces(NonSequentialDocument document, NonSequentialObjectDefinition item)
    {
        return item.Parameters switch
        {
            BooleanSolidParameters boolean => BooleanFaces(document, boolean),
            MemsMirrorParameters mems => mems.Faces(),
            LensArrayParameters array => ArrayFaces(document, array),
            FreeformZParameters profile => profile.Faces(),
            SweptObjectParameters sweep => sweep.Section(document).Faces(),
            Core.NonSequential.TorusSurfaceParameters torus => torus.Faces(),
            Core.NonSequential.ConeShellParameters shell => ConeShell(shell),
            Core.NonSequential.ConicSurfaceParameters sheet => ConicSheet(sheet),
            CylindricalSurfaceParameters sheet => sheet.Faces(),
            DetectorVolumeParameters volume => Box(2 * volume.HalfWidthX, 2 * volume.HalfWidthY, 2 * volume.HalfWidthZ),
            RectangularLensletArrayParameters lenslets => lenslets.Faces(),
            PlaneRectangleParameters value => Plane(value.WidthMillimeters, value.HeightMillimeters),
            DetectorRectangleParameters { Polar: { } polar } => polar.Faces(),
            DetectorRectangleParameters value => Plane(value.WidthMillimeters, value.HeightMillimeters),
            SphereParameters value => Sphere(value.RadiusMillimeters),
            CylinderParameters { EndPlanes: { } caps } value => Cylinder(value.RadiusMillimeters, value.LengthMillimeters)
                .Select(face => face.Select(p => p with
                {
                    Z = p.Z + value.LengthMillimeters / 2 +
                    (p.Z < 0 ? caps.FrontSlope.X * p.X + caps.FrontSlope.Y * p.Y : caps.BackSlope.X * p.X + caps.BackSlope.Y * p.Y)
                }).ToArray()).ToArray(),
            CylinderParameters value => Cylinder(value.RadiusMillimeters, value.LengthMillimeters),
            BoxParameters { FrontReferenced: true } prism => Box(prism.WidthMillimeters, prism.HeightMillimeters, prism.LengthMillimeters)
                .Select(face => face.Select(p => p + new Vector3D(0, 0, prism.LengthMillimeters / 2)).ToArray()).ToArray(),
            BoxParameters value => Box(value.WidthMillimeters, value.HeightMillimeters, value.LengthMillimeters),
            StandardLensParameters { Fresnel: { } profile } => profile.Faces(),
            StandardLensParameters { Toroid: not null } lens => ToroidalLensBoundary.Faces(lens),
            StandardLensParameters value => Lens(value),
            OpticalSystemDesign.Core.NonSequential.OpticalAssemblyParameters value => OpticalAssembly(value),
            MeshObjectParameters value => Mesh(document.FindMeshAsset(value.MeshAssetId), value.StepDisplay?.Scale ?? 1),
            SourceRadialParameters r when r.XHalfWidth != 0 || r.YHalfWidth != 0 =>
                r.XHalfWidth < 0 || r.YHalfWidth < 0 ? Ellipse(2 * Math.Abs(r.XHalfWidth), 2 * Math.Abs(r.YHalfWidth))
                    : Plane(2 * r.XHalfWidth, 2 * r.YHalfWidth),
            SourceRayParameters or SourcePointParameters or SourceRadialParameters => Plane(0.5, 0.5),
            SourceRectangleParameters value => Plane(value.WidthMillimeters, value.HeightMillimeters),
            SourceGaussianParameters value => Ellipse(value.WaistXMillimeters * 2, value.WaistYMillimeters * 2),
            SourceFilamentParameters value => value.SymbolFaces(),
            SourceFileParameters file => FileSource(file),
            SourceEllipseParameters { HexagonalArray: { } hex } source => hex.Centers()
                .SelectMany(center => Ellipse(source.WidthMillimeters, source.HeightMillimeters)
                    .Select(face => face.Select(p => p + center).ToArray())).ToArray(),
            SourceEllipseParameters value => Ellipse(value.WidthMillimeters, value.HeightMillimeters),
            SourceDiodeParameters diode => (
                from i in Enumerable.Range(0, diode.X.Count)
                from j in Enumerable.Range(0, diode.Y.Count)
                let center = new Vector3D(diode.X.Offset(i), diode.Y.Offset(j), 0)
                select Plane(diode.X.HalfWidth == 0 ? 0.5 : 2 * diode.X.HalfWidth, diode.Y.HalfWidth == 0 ? 0.5 : 2 * diode.Y.HalfWidth)[0]
                    .Select(p => p + center).ToArray()).ToArray(),
            SourceTwoAngleParameters value => value.Shape == OpticalSystemDesign.Core.NonSequential.NonSequentialSourceApertureShape.Ellipse
                ? Ellipse(value.WidthMillimeters, value.HeightMillimeters)
                : Plane(value.WidthMillimeters, value.HeightMillimeters),
            SourceVolumeRectangleParameters value => Box(value.WidthMillimeters, value.HeightMillimeters, value.DepthMillimeters),
            SourceVolumeEllipseParameters value => Ellipsoid(
                value.SemiAxisXMillimeters, value.SemiAxisYMillimeters, value.SemiAxisZMillimeters),
            SourceVolumeCylinderParameters value => Cylinder(
                value.RadiusXMillimeters, value.RadiusYMillimeters, value.LengthMillimeters)
                .Where((_, i) => !value.SurfaceOnly || i >= 2)
                .Select(face => face.Select(p => p + new Vector3D(0, 0, value.FrontOrigin ? value.LengthMillimeters / 2 : 0)).ToArray()).ToArray(),
            _ => Array.Empty<Vector3D[]>()
        };
    }

    private static Vector3D[][] ArrayFaces(NonSequentialDocument document, LensArrayParameters array)
    {
        // Build the template once; rendering an array must not repeat CSG clipping
        // for every instance or substitute its complete parent outlines.
        var source = array.Template(document);
        var template = source.Parameters is BooleanSolidParameters solid && array.Placements.Count > 64
            ? BooleanFaces(document, solid, 1, 2, 16) : LocalFaces(document, source);
        if ((long)template.Length * array.Placements.Count > 1_000_000)
            throw new InvalidOperationException("阵列显示超过一百万个面的预算。");
        return array.Placements.SelectMany(frame => template.Select(face => face.Select(frame.ToGlobalPoint).ToArray())).ToArray();
    }

    private static Vector3D[][] BooleanFaces(NonSequentialDocument document, BooleanSolidParameters solid, int maximumDepth = 4,
        int radial = 5, int angular = 32)
    {
        // Rendering alone is faceted. Physical intersections always use the original parent surfaces.
        var faces = new List<Vector3D[]>();
        for (var parent = 0; parent < solid.ParentIds.Count; parent++)
        {
            var item = document.FindObject(solid.ParentIds[parent]);
            var surfaceFaces = item.Parameters is StandardLensParameters { Fresnel: null, Toroid: null } lens
                ? Lens(lens, radial, angular) : LocalFaces(document, item);
            foreach (var face in surfaceFaces)
            {
                var vertices = face.Select(p => document.ToLocalPoint(solid.FrameId, document.ToWorldPoint(item.Id, p))).ToArray();
                if (vertices.Length < 3) continue;
                var center = vertices.Aggregate(Vector3D.Zero, (a, b) => a + b) * (1d / vertices.Length);
                for (var i = 0; i < vertices.Length; i++) Triangle(center, vertices[i], vertices[(i + 1) % vertices.Length], 0, parent);
            }
        }
        return faces.ToArray();

        void Triangle(Vector3D a, Vector3D b, Vector3D c, int depth, int parent)
        {
            OpticalSystemDesign.Core.Services.ComputationCancellation.ThrowIfCancellationRequested();
            if (faces.Count >= 200_000) throw new InvalidOperationException("组合实体显示超过面数预算。");
            var center = (a + b + c) * (1d / 3);
            int Contribution(Vector3D p) => NonSequentialDocumentTracer.BooleanFaceContribution(document, solid, parent, p);
            var middle = Contribution(center);
            // Subdivide large original faces once even when all vertices miss a small central cutout.
            if (depth == 0 || depth < maximumDepth && (Contribution(a) != middle || Contribution(b) != middle || Contribution(c) != middle))
            {
                var ab = (a + b) * .5; var bc = (b + c) * .5; var ca = (c + a) * .5;
                Triangle(a, ab, ca, depth + 1, parent); Triangle(ab, b, bc, depth + 1, parent);
                Triangle(ca, bc, c, depth + 1, parent); Triangle(ab, bc, ca, depth + 1, parent); return;
            }
            if (middle != 0) faces.Add(middle > 0 ? [a, b, c] : [c, b, a]);
        }
    }

    private static Vector3D[][] ConeShell(Core.NonSequential.ConeShellParameters shell)
    {
        const int sides = 64;
        var front = Ring(shell.R1, shell.R1, shell.Z1, sides);
        var back = Ring(shell.R2, shell.R2, shell.Z2, sides);
        return Enumerable.Range(0, sides).Select(i =>
        {
            int next = (i + 1) % sides;
            return new[] { front[i], front[next], back[next], back[i] }.Distinct().ToArray();
        }).ToArray();
    }

    private static Vector3D[][] ConicSheet(Core.NonSequential.ConicSurfaceParameters sheet)
    {
        var geometry = new Core.Geometries.StandardGeometry(sheet.Radius, sheet.Conic);
        Vector3D Point(double x, double y) => new(x, y, geometry.Sag(x, y));
        var faces = new List<Vector3D[]>();
        if (sheet.Polygon is { } vertices)
        {
            // Break at each vertex Y. Between breaks even concave outlines consist of trapezoids.
            var levels = vertices.Select(v => v.Y).Distinct().Order().ToArray();
            var edges = vertices.Zip(vertices.Skip(1).Append(vertices[0]), (a, b) => (a, b))
                .Where(e => e.a.Y != e.b.Y).ToArray();
            var spacing = Math.Max(sheet.OuterX, sheet.OuterY) / 6;
            for (var row = 1; row < levels.Length; row++)
            {
                var y0 = levels[row - 1]; var y1 = levels[row]; var mid = (y0 + y1) / 2;
                var active = edges.Where(e => mid > Math.Min(e.a.Y, e.b.Y) && mid < Math.Max(e.a.Y, e.b.Y))
                    .OrderBy(e => X(e, mid)).ToArray();
                for (var pair = 1; pair < active.Length; pair += 2)
                {
                    var left = active[pair - 1]; var right = active[pair];
                    var nx = Math.Max(1, (int)Math.Ceiling(Math.Max(X(right, y0) - X(left, y0), X(right, y1) - X(left, y1)) / spacing));
                    var ny = Math.Max(1, (int)Math.Ceiling((y1 - y0) / spacing));
                    Vector3D Vertex(int i, int j)
                    {
                        var y = y0 + (y1 - y0) * j / ny;
                        return Point(X(left, y) + (X(right, y) - X(left, y)) * i / nx, y);
                    }
                    for (var j = 0; j < ny; j++)
                        for (var i = 0; i < nx; i++) faces.Add([Vertex(i, j), Vertex(i + 1, j), Vertex(i + 1, j + 1), Vertex(i, j + 1)]);
                }
            }
            static double X((Core.NonSequential.NscApertureVertex a, Core.NonSequential.NscApertureVertex b) e, double y) =>
                e.a.X + (y - e.a.Y) * (e.b.X - e.a.X) / (e.b.Y - e.a.Y);
        }
        else
        {
            const int angles = 64;
            int rings = sheet.Radius == 0 ? 1 : 8;
            // Sample the equator explicitly when a sheet continues onto its far branch.
            double start = 0, stop = 0;
            int equatorRing = 0;
            if (sheet.FarRim)
            {
                start = Math.Asin(sheet.InnerX / sheet.Equator);
                stop = Math.PI - Math.Asin(sheet.OuterX / sheet.Equator);
                equatorRing = Math.Clamp((int)Math.Round(rings * (Math.PI / 2 - start) / (stop - start)), 1, rings);
                if (stop > Math.PI / 2) equatorRing = Math.Min(equatorRing, rings - 1);
            }
            Vector3D Vertex(int radial, int angular)
            {
                var t = (double)radial / rings;
                var angle = 2 * Math.PI * angular / angles;
                if (sheet.FarRim)
                {
                    var phi = radial <= equatorRing
                        ? start + (Math.PI / 2 - start) * radial / equatorRing
                        : Math.PI / 2 + (stop - Math.PI / 2) * (radial - equatorRing) / (rings - equatorRing);
                    var radius = sheet.Equator * Math.Sin(phi);
                    return new(radius * Math.Cos(angle), radius * Math.Sin(angle), sheet.Radius * (1 - Math.Cos(phi)) / (1 + sheet.Conic));
                }
                return Point((sheet.InnerX + t * (sheet.OuterX - sheet.InnerX)) * Math.Cos(angle),
                    (sheet.InnerY + t * (sheet.OuterY - sheet.InnerY)) * Math.Sin(angle));
            }
            for (var r = 0; r < rings; r++)
                for (var i = 0; i < angles; i++)
                    faces.Add(r == 0 && sheet.InnerX == 0 ? [Vertex(0, i), Vertex(1, i), Vertex(1, i + 1)]
                        : [Vertex(r, i), Vertex(r + 1, i), Vertex(r + 1, i + 1), Vertex(r, i + 1)]);
        }
        return faces.ToArray();
    }

    private static Vector3D[][] Plane(double width, double height) => new[]
    {
        new[]
        {
            new Vector3D(-width / 2, -height / 2, 0), new Vector3D(width / 2, -height / 2, 0),
            new Vector3D(width / 2, height / 2, 0), new Vector3D(-width / 2, height / 2, 0)
        }
    };

    private static Vector3D[][] Ellipse(double width, double height) => new[]
    {
        Enumerable.Range(0, 32).Select(index => new Vector3D(
            width / 2 * Math.Cos(2 * Math.PI * index / 32),
            height / 2 * Math.Sin(2 * Math.PI * index / 32),
            0)).ToArray()
    };

    private static Vector3D[][] FileSource(SourceFileParameters file)
    {
        var (center, size) = file.Envelope();
        var faces = size.Length == 0 ? Plane(.5, .5) : Box(size.X, size.Y, size.Z);
        return faces.Select(face => face.Select(p => p + center).ToArray()).ToArray();
    }

    private static Vector3D[][] Box(double width, double height, double length)
    {
        var x = width / 2; var y = height / 2; var z = length / 2;
        var p = new[]
        {
            new Vector3D(-x,-y,-z), new Vector3D(x,-y,-z), new Vector3D(x,y,-z), new Vector3D(-x,y,-z),
            new Vector3D(-x,-y,z), new Vector3D(x,-y,z), new Vector3D(x,y,z), new Vector3D(-x,y,z)
        };
        return new[]
        {
            new[] { p[0], p[3], p[2], p[1] }, new[] { p[4], p[5], p[6], p[7] },
            new[] { p[0], p[1], p[5], p[4] }, new[] { p[1], p[2], p[6], p[5] },
            new[] { p[2], p[3], p[7], p[6] }, new[] { p[3], p[0], p[4], p[7] }
        };
    }

    private static Vector3D[][] Cylinder(double radius, double length)
        => Cylinder(radius, radius, length);

    private static Vector3D[][] Cylinder(double radiusX, double radiusY, double length)
    {
        const int count = 32;
        var lower = Ring(radiusX, radiusY, -length / 2, count);
        var upper = Ring(radiusX, radiusY, length / 2, count);
        var faces = new List<Vector3D[]> { lower.Reverse().ToArray(), upper };
        for (var index = 0; index < count; index++)
        {
            var next = (index + 1) % count;
            faces.Add(new[] { lower[index], lower[next], upper[next], upper[index] });
        }
        return faces.ToArray();
    }

    private static Vector3D[][] Sphere(double radius)
        => Ellipsoid(radius, radius, radius);

    private static Vector3D[][] Ellipsoid(double radiusX, double radiusY, double radiusZ)
    {
        const int latitude = 12;
        const int longitude = 24;
        var faces = new List<Vector3D[]>();
        for (var lat = 0; lat < latitude; lat++)
        {
            var a0 = -Math.PI / 2 + Math.PI * lat / latitude;
            var a1 = -Math.PI / 2 + Math.PI * (lat + 1) / latitude;
            for (var lon = 0; lon < longitude; lon++)
            {
                var p0 = 2 * Math.PI * lon / longitude;
                var p1 = 2 * Math.PI * (lon + 1) / longitude;
                faces.Add(new[] { Point(a0, p0), Point(a0, p1), Point(a1, p1), Point(a1, p0) });
            }
        }
        return faces.ToArray();
        Vector3D Point(double latitudeAngle, double longitudeAngle) => new(
            radiusX * Math.Cos(latitudeAngle) * Math.Cos(longitudeAngle),
            radiusY * Math.Cos(latitudeAngle) * Math.Sin(longitudeAngle),
            radiusZ * Math.Sin(latitudeAngle));
    }

    private static Vector3D[][] Lens(StandardLensParameters lens, int radial = 5, int angular = 32)
    {
        var front = new StandardGeometry(lens.FrontRadiusMillimeters, lens.FrontConic);
        var back = new StandardGeometry(lens.BackRadiusMillimeters, lens.BackConic);
        var backRadius = lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters;
        var frontRings = Rings(front, 0, lens.FrontClearRadius ?? lens.SemiDiameterMillimeters, lens.SemiDiameterMillimeters);
        var backRings = Rings(back, lens.CenterThicknessMillimeters, lens.BackClearRadius ?? backRadius, backRadius);
        var faces = new List<Vector3D[]>();
        AddSurface(frontRings, reverse: true);
        AddSurface(backRings, reverse: false);
        var frontRim = frontRings[^1];
        var backRim = backRings[^1];
        for (var index = 0; index < angular; index++)
        {
            var next = (index + 1) % angular;
            faces.Add(new[] { frontRim[index], frontRim[next], backRim[next], backRim[index] });
        }
        if (lens.InnerRadiusMillimeters > 0)
            for (var i = 0; i < angular; i++)
            { var next = (i + 1) % angular; faces.Add([frontRings[0][next], frontRings[0][i], backRings[0][i], backRings[0][next]]); }
        return faces.ToArray();

        Vector3D[][] Rings(StandardGeometry geometry, double offset, double clear, double edge)
        {
            var values = new Vector3D[radial + (clear < edge ? 2 : 1)][];
            for (var r = 0; r < values.Length; r++)
            {
                var radius = r > radial ? edge : lens.InnerRadiusMillimeters + (clear - lens.InnerRadiusMillimeters) * r / radial;
                var z = offset + (r < radial ? geometry.Sag(radius, 0)
                    : StandardLensBoundary.SagAtRadius(geometry.Radius, geometry.Conic, clear));
                values[r] = Enumerable.Range(0, angular).Select(index =>
                {
                    var angle = 2 * Math.PI * index / angular;
                    var x = radius * Math.Cos(angle); var y = radius * Math.Sin(angle);
                    return new Vector3D(x, y, z);
                }).ToArray();
            }
            return values;
        }
        void AddSurface(Vector3D[][] rings, bool reverse)
        {
            for (var r = 0; r + 1 < rings.Length; r++)
                for (var index = 0; index < angular; index++)
                {
                    var next = (index + 1) % angular;
                    var face = new[] { rings[r][index], rings[r + 1][index], rings[r + 1][next], rings[r][next] };
                    faces.Add(reverse ? face.Reverse().ToArray() : face);
                }
        }
    }

    private static Vector3D[][] OpticalAssembly(OpticalSystemDesign.Core.NonSequential.OpticalAssemblyParameters assembly)
    {
        const int angular = 24, radial = 4; var result = new List<Vector3D[]>(); var rims = new List<Vector3D[]>();
        for (int faceIndex = 0; faceIndex < assembly.Interfaces.Count; faceIndex++)
        {
            var face = assembly.Interfaces[faceIndex];
            var fractions = Enumerable.Range(0, radial + 1).Select(i => (double)i / radial);
            if (face.FlatLandStartMillimeters is double cap)
                fractions = fractions.Append(cap / face.MechanicalSemiDiameterMillimeters).Distinct().Order();
            var rings = fractions.Select(fraction => Enumerable.Range(0, angular).Select(j =>
                assembly.EvaluateSurfacePoint(faceIndex, fraction, 2 * Math.PI * j / angular)).ToArray()).ToArray();
            for (int i = 0; i < rings.Length - 1; i++) for (int j = 0; j < angular; j++) result.Add([rings[i][j], rings[i][(j + 1) % angular], rings[i + 1][(j + 1) % angular], rings[i + 1][j]]);
            rims.Add(rings[^1]);
        }
        for (int i = 0; i < rims.Count - 1; i++)
            if (!assembly.IsAmbientRegion(i))
                for (int j = 0; j < angular; j++) result.Add([rims[i][j], rims[i][(j + 1) % angular], rims[i + 1][(j + 1) % angular], rims[i + 1][j]]);
        return result.ToArray();
    }

    private static Vector3D[][] Mesh(NonSequentialMeshAsset asset, double scale = 1)
    {
        var geometry = asset.GetGeometry();
        if (asset.SourceFormat is NonSequentialPrism.Format or NonSequentialPrism.VertexFormat && NonSequentialPrism.DisplayFaces(geometry) is { } faces)
            return faces;
        return geometry.Triangles
            .Select(triangle => new[]
            {
                geometry.Vertices[triangle.A] * scale,
                geometry.Vertices[triangle.B] * scale,
                geometry.Vertices[triangle.C] * scale
            })
            .ToArray();
    }

    private static Vector3D[] Ring(double radiusX, double radiusY, double z, int count) => Enumerable.Range(0, count)
        .Select(index => new Vector3D(radiusX * Math.Cos(2 * Math.PI * index / count), radiusY * Math.Sin(2 * Math.PI * index / count), z)).ToArray();

}
