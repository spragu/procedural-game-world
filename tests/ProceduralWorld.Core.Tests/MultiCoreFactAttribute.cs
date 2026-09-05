namespace ProceduralWorld.Core.Tests;

public sealed class MultiCoreFactAttribute : FactAttribute
{
    public MultiCoreFactAttribute()
    {
        if (Environment.ProcessorCount < 2)
            Skip = "Requires at least two available processors to exercise dedicated workers.";
    }
}