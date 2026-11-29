using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Services;

public static partial class IlluminationMetrics
{
    private sealed partial class Integrator
    {
        private RayTraceSample PrepareFrame(bool nativeTiltedCoordinates = false)
        {
            var source = _generate(0, 0);
            var chief = _optic.SequentialRayTracer.DiagnoseAperturesForPower(source, _cancellation, stopAtIncidentImage: true,
                ignoreScalarTransmission: !_includeScalarTransmission, capabilityPreflightCompleted: true).UnclippedImage
                ?? throw Unavailable("the geometric chief ray does not reach the image surface");
            var localHit = _image.CoordinateSystem.ToLocalPoint(chief.Position);
            var normal = Normalize(_image.Geometry.SurfaceNormal(localHit));
            if (nativeTiltedCoordinates)
            {
                // Keep the projected local X axis even for a steep TILTSURF.
                // Form it from the two perpendicular directions without cancellation.
                var yzLength = double.Hypot(normal.Y, normal.Z);
                _tangentY = new(0, normal.Z / yzLength, -normal.Y / yzLength);
                _tangentX = Normalize(Cross(_tangentY, normal));
                return chief;
            }
            var reference = Math.Abs(normal.X) < 0.95 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
            _tangentX = Normalize(reference - normal * Dot(reference, normal));
            _tangentY = Normalize(Cross(normal, _tangentX));
            return chief;
        }

        // Existence of an open transmitting angular pupil only. This is never
        // returned as an absolute projected area, F-number or irradiance.
        internal IlluminationPupilSupport InspectSupport(int density)
        {
            PrepareFrame();
            Node? first = null; Node? second = null; var positive = false;
            var pupils = ApertureSampler.GenerateGaussianQuadrature(Math.Clamp(density, 2, 32), Math.Clamp(6 * density, 12, 72));
            foreach (var pupil in pupils)
            {
                var node = Sample(pupil.X, pupil.Y);
                if (!node.Inside || node.Weight <= 0) continue;
                if (first is not { } a) first = node;
                else if (second is not { } b)
                { if (Math.Abs(node.L - a.L) + Math.Abs(node.M - a.M) > 1e-14) second = node; }
                else if (Math.Abs(SignedArea(a, b, node)) > 1e-22) positive = true;
            }
            return new(positive, _validRays, _nodes.Count);
        }
    }
}
