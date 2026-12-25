using Aegis.Wpf.Services.Configuration;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class ConfigurationSettingEditorTests
{
    [Fact]
    public void Boolean_policy_property_uses_boolean_editor_and_updates_value_text()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Enabled), ConfigurationValueKind.Boolean, "true", typeof(bool));

        setting.EditorKind.Should().Be(ConfigurationEditorKind.Boolean);
        setting.BooleanValue.Should().BeTrue();

        setting.BooleanValue = false;

        setting.ValueText.Should().Be("false");
        setting.IsDirty.Should().BeTrue();
        setting.HasError.Should().BeFalse();
    }

    [Fact]
    public void Numeric_policy_property_uses_numeric_editor_and_rejects_invalid_values()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Threshold), ConfigurationValueKind.Number, "12", typeof(int));

        setting.EditorKind.Should().Be(ConfigurationEditorKind.Number);
        setting.HasError.Should().BeFalse();

        setting.ValueText = "not-a-number";

        setting.HasError.Should().BeTrue();
        setting.Error.Should().Contain("numeric");
    }

    [Fact]
    public void Numeric_policy_property_rejects_values_outside_declared_clr_range()
    {
        var setting = CreateSetting(nameof(SamplePolicy.SmallThreshold), ConfigurationValueKind.Number, "12", typeof(byte));

        setting.ValueText = "999";

        setting.HasError.Should().BeTrue();
        setting.Error.Should().Contain(nameof(Byte));
    }

    [Fact]
    public void Enum_policy_property_exposes_declared_values_and_updates_serialized_value()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Mode), ConfigurationValueKind.String, "Strict", typeof(SampleMode));

        setting.EditorKind.Should().Be(ConfigurationEditorKind.Enumeration);
        setting.EnumOptions.Should().Equal("Advisory", "Strict", "Ignored");
        setting.EnumValue.Should().Be("Strict");

        setting.EnumValue = "Ignored";

        setting.ValueText.Should().Be("Ignored");
        setting.HasError.Should().BeFalse();
    }

    [Fact]
    public void Enum_policy_property_rejects_undefined_numeric_values()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Mode), ConfigurationValueKind.String, "Strict", typeof(SampleMode));

        setting.ValueText = "999";

        setting.HasError.Should().BeTrue();
        setting.Error.Should().Contain("declared");
    }

    [Fact]
    public void String_policy_property_keeps_text_editor()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Name), ConfigurationValueKind.String, "Initial", typeof(string));

        setting.EditorKind.Should().Be(ConfigurationEditorKind.Text);

        setting.ValueText = "Updated";

        setting.ValueText.Should().Be("Updated");
        setting.HasError.Should().BeFalse();
    }

    private static ConfigurationSetting CreateSetting(
        string name,
        ConfigurationValueKind kind,
        string value,
        Type expectedType) =>
        new(
            ["SamplePolicy", name],
            kind,
            value,
            "Test policy setting.",
            value,
            expectedType);

    private sealed class SamplePolicy
    {
        public bool Enabled { get; set; }
        public int Threshold { get; set; }
        public byte SmallThreshold { get; set; }
        public SampleMode Mode { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private enum SampleMode
    {
        Advisory,
        Strict,
        Ignored
    }
}
