using Avalonia.Threading;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class AnalysisPanel
{
    // At most one UI callback is pending per run, even when the engine reports on many threads.
    private sealed class AnalysisProgressObserver(AnalysisPanel owner, int generation) : IProgress<AnalysisProgressDto>
    {
        private readonly object _gate = new();
        private AnalysisProgressDto? _latest;
        private bool _pending;

        public void Report(AnalysisProgressDto value)
        {
            lock (_gate)
            {
                _latest = value;
                if (_pending) return;
                _pending = true;
            }
            Dispatcher.UIThread.Post(() =>
            {
                AnalysisProgressDto update;
                lock (_gate) { update = _latest!; _pending = false; }
                if (owner._disposed || generation != owner._generation || !owner._isRunning) return;
                var phase = update.Stage switch
                {
                    AnalysisComputationStage.Preparing => "正在准备分析…",
                    AnalysisComputationStage.RayTracing => "正在追迹光线…",
                    AnalysisComputationStage.Diffraction => "正在计算衍射…",
                    AnalysisComputationStage.Polarization => "正在计算偏振…",
                    AnalysisComputationStage.PreparingResults => "正在整理结果…",
                    AnalysisComputationStage.Illumination => "正在积分照度…",
                    AnalysisComputationStage.PointSpreadFunctions => "正在计算点扩散函数…",
                    AnalysisComputationStage.Convolution => "正在合成图像…",
                    AnalysisComputationStage.Distortion => "正在映射探测器…",
                    _ => "正在计算…"
                };
                var message = UiLocalization.Text(phase);
                if (update.Total > 0)
                {
                    var completed = Math.Clamp(update.Completed, 0, update.Total);
                    var percent = (int)(100d * completed / update.Total);
                    message = UiLocalization.Format("{0} 当前步骤 {1}%（{2}/{3}）", message, percent, completed, update.Total);
                }
                owner._operationStatus.ReportProgress(update.Completed, update.Total, message);
            });
        }
    }
}
