using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class AnalysisService
{
    // Inline forwarding avoids capturing a UI context in the scientific engine.
    // Bound notifications from inner loops; the UI also coalesces pending updates.
    private sealed class AnalysisProgressObserver(IProgress<AnalysisProgressDto>? target)
        : IProgress<ComputationProgressUpdate>
    {
        private readonly object _gate = new();
        private ComputationProgressUpdate? _last;
        private long _reportedAt;

        public void Report(ComputationProgressUpdate value)
        {
            if (target is null) return;
            lock (_gate)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_last is { } last && last.Stage == value.Stage && last.Total == value.Total
                    && value.Completed >= last.Completed && value.Completed < value.Total
                    && System.Diagnostics.Stopwatch.GetElapsedTime(_reportedAt, now).TotalMilliseconds < 100) return;
                _last = value;
                _reportedAt = now;
                var stage = value.Stage switch
                {
                    ComputationStage.RayTracing => AnalysisComputationStage.RayTracing,
                    ComputationStage.Diffraction => AnalysisComputationStage.Diffraction,
                    ComputationStage.Polarization => AnalysisComputationStage.Polarization,
                    ComputationStage.PreparingResults => AnalysisComputationStage.PreparingResults,
                    ComputationStage.Illumination => AnalysisComputationStage.Illumination,
                    ComputationStage.PointSpreadFunctions => AnalysisComputationStage.PointSpreadFunctions,
                    ComputationStage.Convolution => AnalysisComputationStage.Convolution,
                    ComputationStage.Distortion => AnalysisComputationStage.Distortion,
                    _ => AnalysisComputationStage.Computing
                };
                target.Report(new(stage, value.Completed, value.Total));
            }
        }
    }
}
