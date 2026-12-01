using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class OptimizationService
{
    public IReadOnlyList<UserOperandProgramDto> GetUserOperandPrograms()
    {
        lock (Gate) return Runtime.GetUserOperandPrograms().Select(binding => new UserOperandProgramDto(binding.Number, binding.ExecutablePath, binding.Sha256)).ToArray();
    }
    public UserOperandProgramDto BindUserOperandProgram(int number, string path)
    {
        var binding = UserOperandProgramBinding.Create(number, path);
        lock (Gate) Runtime.BindUserOperandProgram(binding);
        return new(number, binding.ExecutablePath, binding.Sha256);
    }
    public void RestoreUserOperandProgram(UserOperandProgramDto binding)
    { lock (Gate) Runtime.BindUserOperandProgram(new(binding.Number, binding.ExecutablePath, binding.Sha256)); }
    public void RemoveUserOperandProgram(int number)
    { lock (Gate) Runtime.RemoveUserOperandProgram(number); }
}
