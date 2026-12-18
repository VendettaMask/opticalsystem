namespace OpticalSystemDesign.Application.Services;

public static class OpticalUserDirectories
{
    public static string Root
    {
        get
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(documents)) documents = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            ArgumentException.ThrowIfNullOrWhiteSpace(documents);
            return Path.Combine(documents, "OpticalSystemDesign");
        }
    }

    public static string RayDatabases => Path.Combine(Root, "Ray Databases");
}
