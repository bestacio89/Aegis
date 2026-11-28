using System;
using System.Collections.Generic;
using Aegis.Wpf.Services.Configuration;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests;

public sealed class ConfigurationStructuredEditorTests
{
    [Fact]
    public void String_collection_uses_collection_editor_and_round_trips_values()
    {
        var setting = CreateSetting(nameof(SamplePolicy.RequiredFiles), ConfigurationValueKind.Array,
            "[\"README.md\",\"LICENSE\"]", typeof(string[]));

        setting.IsStructuredCollection.Should().BeTrue();
        setting.StructuredEntries.Should().HaveCount(2);
        setting.StructuredEntries[0].ValueText.Should().Be("README.md");

        setting.StructuredEntries[0].ValueText = "CONTRIBUTING.md";

        setting.TryCreateNode(out var node, out var error).Should().BeTrue(error);
        node!.ToJsonString().Should().Be("[\"CONTRIBUTING.md\",\"LICENSE\"]");
        setting.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void Collection_editor_supports_add_remove_and_reorder()
    {
        var setting = CreateSetting(nameof(SamplePolicy.RequiredFiles), ConfigurationValueKind.Array, "[]", typeof(string[]));

        setting.AddStructuredEntry();
        setting.AddStructuredEntry();
        setting.StructuredEntries[0].ValueText = "README.md";
        setting.StructuredEntries[1].ValueText = "LICENSE";

        setting.StructuredEntries[1].MoveUpCommand.Execute(null);

        setting.StructuredEntries[0].ValueText.Should().Be("LICENSE");
        setting.StructuredEntries[1].ValueText.Should().Be("README.md");
        setting.StructuredEntries[0].CanMoveUp.Should().BeFalse();
        setting.StructuredEntries[0].CanMoveDown.Should().BeTrue();

        setting.StructuredEntries[0].RemoveCommand.Execute(null);

        setting.StructuredEntries.Should().ContainSingle();
        setting.TryCreateNode(out var node, out var error).Should().BeTrue(error);
        node!.ToJsonString().Should().Be("[\"README.md\"]");
    }

    [Fact]
    public void String_array_mapping_uses_nested_collection_values()
    {
        var setting = CreateSetting(nameof(SamplePolicy.LayerHints), ConfigurationValueKind.Object,
            "{\"Domain\":[\"Core\",\"Entities\"]}", typeof(Dictionary<string, string[]>));

        setting.IsStructuredMapping.Should().BeTrue();
        setting.StructuredEntries.Should().ContainSingle();
        setting.StructuredEntries[0].IsCollectionValue.Should().BeTrue();
        setting.StructuredEntries[0].CollectionValues.Should().HaveCount(2);
        setting.StructuredEntries[0].CollectionValues[1].ValueText = "Models";

        setting.StructuredEntries[0].AddCollectionValue();
        var addedValue = setting.StructuredEntries[0].CollectionValues[2];
        addedValue.ValueText = "DTOs";
        addedValue.MoveUpCommand.Execute(null);

        setting.StructuredEntries[0].CollectionValues[1].Should().BeSameAs(addedValue);
        addedValue.ValueText.Should().Be("DTOs");
        addedValue.RemoveCommand.Execute(null);

        setting.TryCreateNode(out var node, out var error).Should().BeTrue(error);
        node!.ToJsonString().Should().Be("{\"Domain\":[\"Core\",\"Models\"]}");
    }

    [Fact]
    public void Mismatched_structured_shape_uses_repairable_json_editor()
    {
        var setting = CreateSetting(nameof(SamplePolicy.LayerHints), ConfigurationValueKind.String,
            "invalid-json", typeof(Dictionary<string, string[]>));

        setting.IsStructured.Should().BeTrue();
        setting.IsStructuredEditor.Should().BeFalse();
        setting.HasError.Should().BeTrue();

        setting.ValueText = "{\"Domain\":[\"Core\"]}";

        setting.HasError.Should().BeFalse();
        setting.TryCreateNode(out var node, out var error).Should().BeTrue(error);
        node!.ToJsonString().Should().Be("{\"Domain\":[\"Core\"]}");
    }

    [Fact]
    public void Null_optional_mapping_stays_clean_until_first_entry_is_added()
    {
        var setting = CreateSetting(nameof(SamplePolicy.OptionalOverrides), ConfigurationValueKind.Null,
            "null", typeof(Dictionary<string, bool>));

        setting.IsStructuredEditor.Should().BeTrue();
        setting.HasError.Should().BeFalse();
        setting.IsDirty.Should().BeFalse();

        setting.AddStructuredEntry();
        setting.StructuredEntries[0].Key = "README.md";
        setting.StructuredEntries[0].IsBoolean.Should().BeTrue();
        setting.StructuredEntries[0].BooleanValue = true;

        setting.IsDirty.Should().BeTrue();
        setting.TryCreateNode(out var node, out var error).Should().BeTrue(error);
        node!.ToJsonString().Should().Be("{\"README.md\":true}");
    }

    [Fact]
    public void Clearing_a_null_optional_mapping_preserves_an_explicit_empty_mapping()
    {
        var setting = CreateSetting(nameof(SamplePolicy.OptionalOverrides), ConfigurationValueKind.Null,
            "null", typeof(Dictionary<string, bool>));

        setting.AddStructuredEntry();
        setting.StructuredEntries[0].Key = "README.md";
        setting.StructuredEntries[0].BooleanValue = true;
        setting.StructuredEntries[0].RemoveCommand.Execute(null);

        setting.IsDirty.Should().BeTrue();
        setting.TryCreateNode(out var node, out var error).Should().BeTrue(error);
        node!.ToJsonString().Should().Be("{}");
    }

    [Fact]
    public void Mapping_editor_rejects_duplicate_and_empty_keys()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Thresholds), ConfigurationValueKind.Object,
            "{\"Api\":2.5}", typeof(Dictionary<string, double>));

        setting.AddStructuredEntry();
        setting.StructuredEntries[1].Key = "api";
        setting.StructuredEntries[1].ValueText = "3.0";

        setting.TryCreateNode(out _, out var duplicateError).Should().BeFalse();
        duplicateError.Should().Contain("duplicated");

        setting.StructuredEntries[1].Key = " ";
        setting.TryCreateNode(out _, out var emptyError).Should().BeFalse();
        emptyError.Should().Contain("cannot be empty");
    }

    [Fact]
    public void Mapping_editor_validates_numeric_values_against_declared_value_type()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Thresholds), ConfigurationValueKind.Object,
            "{\"Api\":2.5}", typeof(Dictionary<string, double>));

        setting.StructuredEntries[0].ValueText = "not-a-number";

        setting.HasError.Should().BeTrue();
        setting.Error.Should().Contain("numeric");
    }

    [Fact]
    public void Mapping_editor_restricts_enum_values_to_declared_names()
    {
        var setting = CreateSetting(nameof(SamplePolicy.Enforcement), ConfigurationValueKind.Object,
            "{\"Python\":\"Advisory\"}", typeof(Dictionary<string, SampleMode>));

        setting.StructuredEntries[0].IsEnumeration.Should().BeTrue();
        setting.StructuredEntries[0].EnumOptions.Should().Equal("Advisory", "Strict", "Ignored");
        setting.StructuredEntries[0].ValueText = "999";

        setting.HasError.Should().BeTrue();
        setting.Error.Should().Contain("declared");
    }

    private static ConfigurationSetting CreateSetting(string name, ConfigurationValueKind kind, string value, Type expectedType) =>
        new(["SamplePolicy", name], kind, value, "Structured policy setting.", value, expectedType);

    private sealed class SamplePolicy
    {
        public string[] RequiredFiles { get; set; } = [];
        public Dictionary<string, string[]> LayerHints { get; set; } = new();
        public Dictionary<string, double> Thresholds { get; set; } = new();
        public Dictionary<string, SampleMode> Enforcement { get; set; } = new();
        public Dictionary<string, bool>? OptionalOverrides { get; set; }
    }

    private enum SampleMode
    {
        Advisory,
        Strict,
        Ignored
    }
}
