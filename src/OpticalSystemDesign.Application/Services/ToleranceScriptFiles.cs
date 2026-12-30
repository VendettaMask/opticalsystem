using System.IO.Compression;
using System.Text;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Application.Services;

/// <summary>Collect script files in evaluation order. The user chooses one archive, never a path from the script.</summary>
public static class ToleranceScriptFiles
{
    public static bool HasFiles(TolerancingResultDto result) => Enumerate(result).Any();

    private static IEnumerable<ToleranceScriptOutput> Enumerate(TolerancingResultDto result)
    {
        IEnumerable<ToleranceStageValueDto> AllStages()
        {
            foreach (var stage in result.NominalStages ?? []) yield return stage;
            foreach (var row in result.SensitivityRows.OrderBy(row => row.EvaluationOrder))
            {
                foreach (var stage in row.NegativeStages ?? []) yield return stage;
                foreach (var stage in row.PositiveStages ?? []) yield return stage;
            }
            foreach (var trial in result.TrialRows.OrderBy(row => row.Trial))
                foreach (var stage in trial.Stages ?? []) yield return stage;
        }
        return AllStages().SelectMany(stage => stage.ScriptOutput ?? []).Where(item => item.File.Length > 0);
    }

    public static void WriteArchive(Stream destination, string report, TolerancingResultDto result)
    {
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        using (var writer = new StreamWriter(archive.CreateEntry("tolerance-report.txt").Open(), Encoding.UTF8))
            writer.Write(report);
        foreach (var group in Enumerate(result).GroupBy(line => line.File, StringComparer.OrdinalIgnoreCase))
        {
            if (!ToleranceScriptImporter.ValidLeaf(group.Key)) throw new InvalidDataException("脚本输出文件名无效。");
            using var stream = archive.CreateEntry("script/" + group.Key).Open();
            if (group.LastOrDefault(line => line.Lens is not null)?.Lens is { } lens)
            {
                using var text = new StreamWriter(stream, Encoding.Unicode);
                text.Write(lens);
                continue;
            }
            if (group.Any(line => line.Binary.HasValue))
            {
                using var data = new BinaryWriter(stream);
                foreach (var line in group)
                    if (line.Binary.HasValue) data.Write(line.Binary.Value);
                continue;
            }
            using var output = new StreamWriter(stream, Encoding.UTF8);
            var headers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in group)
            {
                if (line.Header && !headers.Add(line.FileText)) continue;
                output.Write(line.FileText);
                if (!line.NoBreak) output.WriteLine();
            }
        }
    }
}
