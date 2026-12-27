using p3ppc.InputLibrary.Interfaces;
using p3ppc.shift.Template.Configuration;
using System.ComponentModel;

namespace p3ppc.shift.Configuration;

public class Config : Configurable<Config>
{
    [Category("General")]
    [DisplayName("Enable Shift")]
    [Description("On a One More, press the Shift button to pass it to another party member, like Shift in P3R.")]
    [DefaultValue(true)]
    public bool Enabled { get; set; } = true;

    [Category("General")]
    [DisplayName("Shift Button")]
    [Description("Opens and closes the Shift picker on a One More. On keyboard it's whichever key the game binds to this button.")]
    [DefaultValue(InputType.R2)]
    public InputType ShiftButton { get; set; } = InputType.R2;

    [Category("Presentation")]
    [DisplayName("Shift Camera")]
    [Description("Moves the camera while picking and passing the turn. Turn off if another mod's camera clashes with it.")]
    [DefaultValue(true)]
    public bool ShiftCamera { get; set; } = true;

    [Category("Presentation")]
    [DisplayName("Hand-off Scene")]
    [Description("Shows the giver, then the receiver's victory pose, before their turn. Needs Shift Camera.")]
    [DefaultValue(true)]
    public bool ShiftPresentation { get; set; } = true;

    [Category("Debug")]
    [DisplayName("Debug Logging")]
    [Description("Logs extra detail about the picker and turn order.")]
    [DefaultValue(false)]
    public bool DebugLogging { get; set; } = false;
}

public class ConfiguratorMixin : ConfiguratorMixinBase
{
}
