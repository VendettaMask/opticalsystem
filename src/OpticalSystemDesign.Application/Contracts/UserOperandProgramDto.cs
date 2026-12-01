namespace OpticalSystemDesign.Application.Contracts;

/// <summary>Local application preference. Executable paths and trust identities never come from an optical project.</summary>
public sealed record UserOperandProgramDto(int Number, string ExecutablePath, string Sha256);
