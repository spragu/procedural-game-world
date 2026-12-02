using System.Text.Json;
using ProceduralWorld.Core.Archive;

const string usage = "Usage: ProceduralWorld.Tool repack <source.pworld> <output.pworld> <entry-name> <payload-file>";

if (args is ["--help" or "-h"] or ["repack", "--help" or "-h"])
{
    Console.WriteLine(usage);
    return 0;
}

if (args is not ["repack", var source, var output, var entry, var payload])
{
    Console.Error.WriteLine(usage);
    return 2;
}

try
{
    WorldArchiveRepacker.Repack(source, output, entry, payload);
    Console.WriteLine(Path.GetFullPath(output));
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or JsonException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
