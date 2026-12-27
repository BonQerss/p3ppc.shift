using p3ppc.shift.Configuration;
using p3ppc.shift.Template;

namespace p3ppc.shift;

public class Mod : ModBase
{
    private Shift? _shift;

    public Mod(ModContext context)
    {
        if (!Utils.Initialise(context.Logger, context.Configuration, context.ModLoader))
        {
            return;
        }

        if (context.Hooks == null)
        {
            Utils.LogError("Reloaded.Hooks isn't available, so Shift can't load.");
            return;
        }

        Native.Initialise(context.Hooks);
        _shift = new Shift(context.Hooks, context.ModLoader, context.Configuration);
    }

    public override void ConfigurationUpdated(Config configuration)
    {
        Utils.UpdateConfig(configuration);
        _shift?.UpdateConfig(configuration);
        Utils.LogDebug("Config updated.");
    }

    public Mod() { }
}
