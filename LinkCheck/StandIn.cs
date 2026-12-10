using Meitou.Modding;

namespace BountyDossiers;

public sealed class BountyDossiersMod : IMod
{
    public void Initialize(ModContext c) => c.Log("stand-in ready");
}

#if FAIL
public static class Api
{
    public static bool? LocationKnown(string recordId) => throw new InvalidOperationException($"SECRET {recordId}");
}
#endif
