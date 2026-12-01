using System.Collections.Concurrent;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    private readonly ConcurrentDictionary<int, UserOperandProgramBinding> _userOperandPrograms = new();
    public IReadOnlyList<UserOperandProgramBinding> GetUserOperandPrograms() => _userOperandPrograms.Values.OrderBy(binding => binding.Number).ToArray();
    public void BindUserOperandProgram(UserOperandProgramBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (binding.Number is < 0 or > 99 || !Path.IsPathFullyQualified(binding.ExecutablePath) || binding.Sha256 is not { Length: 64 })
            throw new ArgumentException("Invalid local user operand binding.");
        _userOperandPrograms[binding.Number] = binding with { Arguments = Array.AsReadOnly((binding.Arguments ?? []).ToArray()) };
    }
    public void RemoveUserOperandProgram(int number) => _userOperandPrograms.TryRemove(number, out _);
    private IMeritEvaluationServices CreateMeritEvaluationServices() => new MeritRuntimeEvaluationServices(
        _userOperandPrograms.ToDictionary(pair => pair.Key, pair => pair.Value));
}
