using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace Aegis.Wpf.Services.Configuration;

public enum ConfigurationValueKind
{
    String,
    Boolean,
    Number,
    Object,
    Array,
    Null
}

public enum ConfigurationEditorKind
{
    Text,
    Boolean,
    Number,
    Enumeration,
    Structured
}

public sealed class ConfigurationSetting : INotifyPropertyChanged
{
    private string _valueText;
    private string _error = string.Empty;
    private string _originalText;
    private readonly Type? _expectedType;
    private readonly Type? _structuredValueType;
    private readonly bool _isStructuredMapping;
    private readonly bool _isStructuredCollection;
    private bool _structuredIsNull;
    private bool _scalarIsNull;

    private static readonly JsonSerializerOptions ValidationJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public ConfigurationSetting(
        string[] pathSegments,
        ConfigurationValueKind valueKind,
        string valueText,
        string description,
        string defaultValueText,
        Type? expectedType,
        string? schemaError = null)
    {
        PathSegments = pathSegments;
        ValueKind = valueKind;
        _valueText = valueText;
        _structuredIsNull = valueKind == ConfigurationValueKind.Null;
        _scalarIsNull = valueKind == ConfigurationValueKind.Null;
        Description = description;
        DefaultValueText = defaultValueText;
        _expectedType = expectedType;
        Name = pathSegments.LastOrDefault() ?? string.Empty;
        PathDisplay = string.Join("  /  ", pathSegments.Take(Math.Max(0, pathSegments.Length - 1)));

        var effectiveType = Nullable.GetUnderlyingType(expectedType ?? typeof(string)) ?? expectedType;
        _isStructuredMapping = TryGetDictionaryValueType(effectiveType, out var dictionaryValueType);
        if (_isStructuredMapping)
        {
            _structuredValueType = dictionaryValueType;
        }
        else if (TryGetCollectionElementType(effectiveType, out var elementType))
        {
            _isStructuredCollection = true;
            _structuredValueType = elementType;
        }

        var hasCompatibleStructuredShape =
            (_isStructuredMapping && (valueKind is ConfigurationValueKind.Object or ConfigurationValueKind.Null)) ||
            (_isStructuredCollection && (valueKind is ConfigurationValueKind.Array or ConfigurationValueKind.Null));

        EditorKind = valueKind is ConfigurationValueKind.Object or ConfigurationValueKind.Array ||
                     _isStructuredMapping || _isStructuredCollection || hasCompatibleStructuredShape
            ? ConfigurationEditorKind.Structured
            : effectiveType?.IsEnum == true
                ? ConfigurationEditorKind.Enumeration
                : effectiveType == typeof(bool) || valueKind == ConfigurationValueKind.Boolean
                    ? ConfigurationEditorKind.Boolean
                    : IsNumericType(effectiveType) || valueKind == ConfigurationValueKind.Number
                        ? ConfigurationEditorKind.Number
                        : ConfigurationEditorKind.Text;

        EnumOptions = effectiveType?.IsEnum == true ? Enum.GetNames(effectiveType) : [];
        StructuredEntries = new ObservableCollection<ConfigurationStructuredEntry>();
        StructuredEntries.CollectionChanged += OnStructuredEntriesChanged;
        AddStructuredEntryCommand = new RelayCommand(AddStructuredEntry, () => IsStructuredEditor);

        if (IsStructuredEditor)
            InitializeStructuredEntries();

        _originalText = GetCurrentValueText();
        Validate();
        if (!string.IsNullOrWhiteSpace(schemaError))
            Error = schemaError;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string[] PathSegments { get; }
    public ConfigurationValueKind ValueKind { get; }
    public ConfigurationEditorKind EditorKind { get; }
    public string[] EnumOptions { get; }
    public string Name { get; }
    public string PathDisplay { get; }
    public string Description { get; }
    public string DefaultValueText { get; }
    public ObservableCollection<ConfigurationStructuredEntry> StructuredEntries { get; }
    public ICommand AddStructuredEntryCommand { get; }

    public bool IsStructured => EditorKind == ConfigurationEditorKind.Structured;
    public bool IsBoolean => EditorKind == ConfigurationEditorKind.Boolean;
    public bool IsEnumeration => EditorKind == ConfigurationEditorKind.Enumeration;
    public bool IsStructuredMapping => _isStructuredMapping;
    public bool IsStructuredCollection => _isStructuredCollection;
    public bool IsStructuredEditor =>
        IsStructured &&
        ((_isStructuredMapping && (ValueKind is ConfigurationValueKind.Object or ConfigurationValueKind.Null)) ||
         (_isStructuredCollection && (ValueKind is ConfigurationValueKind.Array or ConfigurationValueKind.Null)));

    public string TypeLabel => IsStructuredMapping
        ? "MAPPING"
        : IsStructuredCollection
            ? "COLLECTION"
            : EditorKind switch
            {
                ConfigurationEditorKind.Boolean => "BOOLEAN",
                ConfigurationEditorKind.Number => "NUMBER",
                ConfigurationEditorKind.Enumeration => "ENUM",
                ConfigurationEditorKind.Structured => ValueKind == ConfigurationValueKind.Array ? "JSON ARRAY" : "JSON OBJECT",
                _ => "TEXT"
            };

    public string ValueText
    {
        get => _valueText;
        set
        {
            if (_valueText == value)
                return;

            _valueText = value;
            _scalarIsNull = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BooleanValue));
            OnPropertyChanged(nameof(EnumValue));
            if (!IsStructuredEditor)
            {
                OnPropertyChanged(nameof(IsDirty));
                Validate();
            }
        }
    }

    public bool BooleanValue
    {
        get => bool.TryParse(ValueText, out var value) && value;
        set => ValueText = value ? "true" : "false";
    }

    public string? EnumValue
    {
        get => EnumOptions.Contains(ValueText, StringComparer.OrdinalIgnoreCase)
            ? EnumOptions.First(value => string.Equals(value, ValueText, StringComparison.OrdinalIgnoreCase))
            : null;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
                ValueText = value;
        }
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (_error == value)
                return;

            _error = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public bool IsDirty => !string.Equals(GetCurrentValueText(), _originalText, StringComparison.Ordinal);

    internal void MarkSaved()
    {
        _originalText = GetCurrentValueText();
        Error = string.Empty;
        OnPropertyChanged(nameof(IsDirty));
    }

    public void AddStructuredEntry()
    {
        if (!IsStructuredEditor)
            return;

        _structuredIsNull = false;
        var valueType = _structuredValueType ?? typeof(string);
        var isCollectionValue = IsStructuredMapping && TryGetCollectionElementType(valueType, out _);
        var initialValue = DefaultValue(valueType);
        var entry = new ConfigurationStructuredEntry(
            string.Empty,
            initialValue,
            valueType,
            IsStructuredMapping,
            isCollectionValue);
        entry.PropertyChanged += OnStructuredEntryPropertyChanged;
        entry.SetRemoveAction(RemoveStructuredEntry);
        entry.SetMoveAction(MoveStructuredEntry);
        StructuredEntries.Add(entry);
        Validate();
    }

    internal bool TryCreateNode(out JsonNode? node, out string error)
    {
        node = null;
        error = string.Empty;

        try
        {
            if (_scalarIsNull && !IsStructuredEditor)
            {
                node = null;
                return ValidateExpectedType(null, out error);
            }

            if (IsStructuredEditor)
            {
                if (_structuredIsNull && StructuredEntries.Count == 0)
                {
                    node = null;
                    return ValidateExpectedType(null, out error);
                }

                node = CreateStructuredNode(out error);
                return node is not null && ValidateExpectedType(node, out error);
            }

            switch (EditorKind)
            {
                case ConfigurationEditorKind.Text:
                    node = JsonValue.Create(ValueText);
                    return ValidateExpectedType(node, out error);

                case ConfigurationEditorKind.Boolean:
                    if (!bool.TryParse(ValueText, out var boolean))
                    {
                        error = "Choose an enabled or disabled value.";
                        return false;
                    }

                    node = JsonValue.Create(boolean);
                    return ValidateExpectedType(node, out error);

                case ConfigurationEditorKind.Number:
                    if (!IsValidJsonNumber(ValueText))
                    {
                        error = "Enter a valid numeric value.";
                        return false;
                    }

                    node = JsonNode.Parse(ValueText);
                    return ValidateExpectedType(node, out error);

                case ConfigurationEditorKind.Enumeration:
                    var enumType = Nullable.GetUnderlyingType(_expectedType!) ?? _expectedType!;
                    if (!EnumOptions.Contains(ValueText, StringComparer.OrdinalIgnoreCase) ||
                        !Enum.TryParse(enumType, ValueText, ignoreCase: true, out var enumValue) ||
                        enumValue is null)
                    {
                        error = $"Choose a declared {enumType.Name} value.";
                        return false;
                    }

                    node = JsonValue.Create(enumValue.ToString());
                    return ValidateExpectedType(node, out error);

                case ConfigurationEditorKind.Structured:
                    node = JsonNode.Parse(ValueText);
                    if (ValueKind == ConfigurationValueKind.Object && node is not JsonObject)
                    {
                        error = "This setting requires a JSON object.";
                        node = null;
                        return false;
                    }

                    if (ValueKind == ConfigurationValueKind.Array && node is not JsonArray)
                    {
                        error = "This setting requires a JSON array.";
                        node = null;
                        return false;
                    }

                    return ValidateExpectedType(node, out error);

                default:
                    error = "Unsupported configuration value type.";
                    return false;
            }
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }
        catch (FormatException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private JsonNode? CreateStructuredNode(out string error)
    {
        error = string.Empty;

        if (IsStructuredMapping)
        {
            var mapping = new JsonObject();
            foreach (var entry in StructuredEntries)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    error = "Mapping keys cannot be empty.";
                    return null;
                }

                if (mapping.Any(existing => string.Equals(existing.Key, entry.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    error = $"The mapping key '{entry.Key}' is duplicated (keys are compared case-insensitively).";
                    return null;
                }

                if (!TryCreateEntryValue(entry, out var value, out error))
                    return null;

                mapping[entry.Key] = value;
            }

            return mapping;
        }

        var collection = new JsonArray();
        foreach (var entry in StructuredEntries)
        {
            if (!TryCreateEntryValue(entry, out var value, out error))
                return null;

            collection.Add(value);
        }

        return collection;
    }

    private static bool TryCreateEntryValue(
        ConfigurationStructuredEntry entry,
        out JsonNode? node,
        out string error)
    {
        node = null;
        error = string.Empty;

        if (entry.IsCollectionValue)
        {
            var values = new JsonArray();
            foreach (var item in entry.CollectionValues)
            {
                if (!TryCreateScalarValue(item.ValueType, item.ValueText, out var value, out error))
                    return false;

                values.Add(value);
            }

            node = values;
            return ValidateType(node, entry.ValueType, out error);
        }

        return TryCreateScalarValue(entry.ValueType, entry.ValueText, out node, out error);
    }

    private static bool TryCreateScalarValue(
        Type declaredType,
        string text,
        out JsonNode? node,
        out string error)
    {
        node = null;
        error = string.Empty;
        var valueType = Nullable.GetUnderlyingType(declaredType) ?? declaredType;

        if (valueType == typeof(string))
        {
            node = JsonValue.Create(text);
            return true;
        }

        if (valueType == typeof(bool))
        {
            if (!bool.TryParse(text, out var boolean))
            {
                error = "Enter true or false.";
                return false;
            }

            node = JsonValue.Create(boolean);
            return true;
        }

        if (valueType.IsEnum)
        {
            if (!Enum.GetNames(valueType).Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                error = $"Choose a declared {valueType.Name} value.";
                return false;
            }

            node = JsonValue.Create(text);
            return true;
        }

        if (IsNumericType(valueType))
        {
            if (!IsValidJsonNumber(text))
            {
                error = "Enter a valid numeric value.";
                return false;
            }

            node = JsonNode.Parse(text);
            return ValidateType(node, valueType, out error);
        }

        error = $"Structured values of type '{valueType.Name}' are not supported by this editor.";
        return false;
    }

    private bool ValidateExpectedType(JsonNode? node, out string error)
    {
        if (_expectedType is null)
        {
            error = string.Empty;
            return true;
        }

        return ValidateType(node, _expectedType, out error);
    }

    private static bool ValidateType(JsonNode? node, Type expectedType, out string error)
    {
        error = string.Empty;
        try
        {
            var json = node?.ToJsonString(ValidationJsonOptions) ?? "null";
            _ = JsonSerializer.Deserialize(json, expectedType, ValidationJsonOptions);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or OverflowException)
        {
            error = $"Value is incompatible with the policy model type '{expectedType.Name}': {ex.Message}";
            return false;
        }
    }

    private void InitializeStructuredEntries()
    {
        if (string.IsNullOrWhiteSpace(ValueText) || ValueText == "null")
            return;

        try
        {
            var node = JsonNode.Parse(ValueText);
            if (IsStructuredMapping && node is JsonObject mapping)
            {
                foreach (var property in mapping)
                {
                    var valueType = _structuredValueType ?? typeof(string);
                    var isCollectionValue = TryGetCollectionElementType(valueType, out _);
                    var collectionValues = isCollectionValue && property.Value is JsonArray values
                        ? values.Select(value => GetScalarEditorText(value, TryGetCollectionElementType(valueType, out var elementType) ? elementType! : typeof(string))).ToArray()
                        : Array.Empty<string>();
                    var valueText = isCollectionValue
                        ? string.Empty
                        : GetScalarEditorText(property.Value, valueType);
                    AddEntry(property.Key, valueText, isCollectionValue, collectionValues);
                }
            }
            else if (IsStructuredCollection && node is JsonArray array)
            {
                foreach (var item in array)
                    AddEntry(string.Empty, GetScalarEditorText(item, _structuredValueType ?? typeof(string)), false);
            }
        }
        catch (JsonException)
        {
            // The original JSON validation path reports malformed documents.
        }
    }

    private static string GetScalarEditorText(JsonNode? node, Type valueType)
    {
        var effectiveType = Nullable.GetUnderlyingType(valueType) ?? valueType;
        if (effectiveType == typeof(string) || effectiveType.IsEnum)
            return node?.GetValue<string>() ?? string.Empty;

        return node?.ToJsonString() ?? "null";
    }

    private void AddEntry(
        string key,
        string valueText,
        bool isCollectionValue,
        IEnumerable<string>? collectionValues = null)
    {
        var entry = new ConfigurationStructuredEntry(
            key,
            valueText,
            _structuredValueType ?? typeof(string),
            IsStructuredMapping,
            isCollectionValue);
        if (collectionValues is not null)
            entry.InitializeCollectionValues(collectionValues);
        entry.PropertyChanged += OnStructuredEntryPropertyChanged;
        entry.SetRemoveAction(RemoveStructuredEntry);
        entry.SetMoveAction(MoveStructuredEntry);
        StructuredEntries.Add(entry);
    }

    private void MoveStructuredEntry(ConfigurationStructuredEntry entry, int offset)
    {
        var index = StructuredEntries.IndexOf(entry);
        var targetIndex = index + offset;
        if (index < 0 || targetIndex < 0 || targetIndex >= StructuredEntries.Count)
            return;

        StructuredEntries.Move(index, targetIndex);
    }

    private void RefreshEntryMoveStates()
    {
        for (var index = 0; index < StructuredEntries.Count; index++)
            StructuredEntries[index].SetMoveAvailability(index > 0, index < StructuredEntries.Count - 1);
    }

    private void RemoveStructuredEntry(ConfigurationStructuredEntry entry)
    {
        entry.PropertyChanged -= OnStructuredEntryPropertyChanged;
        StructuredEntries.Remove(entry);
        Validate();
    }

    private void OnStructuredEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshEntryMoveStates();
        OnPropertyChanged(nameof(IsDirty));
        Validate();
    }

    private void OnStructuredEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsDirty));
        Validate();
    }

    private string GetCurrentValueText()
    {
        if (_scalarIsNull && !IsStructuredEditor)
            return "null";

        if (!IsStructuredEditor)
            return ValueText;

        if (_structuredIsNull && StructuredEntries.Count == 0)
            return "null";

        var node = CreateStructuredNode(out var error);
        return node?.ToJsonString() ??
            $"invalid:{error}:{string.Join("|", StructuredEntries.Select(entry => $"{entry.Key}={entry.ValueText}:{string.Join(",", entry.CollectionValues.Select(value => value.ValueText))}"))}";
    }

    private void Validate()
    {
        if (TryCreateNode(out _, out var error))
        {
            Error = string.Empty;
            return;
        }

        Error = error;
    }

    private static string DefaultValue(Type type)
    {
        var effectiveType = Nullable.GetUnderlyingType(type) ?? type;
        if (effectiveType == typeof(bool))
            return "false";
        if (effectiveType.IsEnum)
            return Enum.GetNames(effectiveType).FirstOrDefault() ?? string.Empty;
        if (IsNumericType(effectiveType))
            return "0";
        return string.Empty;
    }

    private static bool TryGetDictionaryValueType(Type? type, out Type? valueType)
    {
        valueType = null;
        if (type is null)
            return false;

        var dictionaryType = type.GetInterfaces()
            .Append(type)
            .FirstOrDefault(candidate =>
                candidate.IsGenericType &&
                candidate.GetGenericTypeDefinition() == typeof(System.Collections.Generic.IDictionary<,>));

        if (dictionaryType is null || dictionaryType.GetGenericArguments()[0] != typeof(string))
            return false;

        valueType = dictionaryType.GetGenericArguments()[1];
        return true;
    }

    private static bool TryGetCollectionElementType(Type? type, out Type? elementType)
    {
        elementType = null;
        if (type is null || type == typeof(string))
            return false;

        if (type.IsArray)
        {
            elementType = type.GetElementType();
            return elementType is not null;
        }

        var collectionType = type.GetInterfaces()
            .Append(type)
            .FirstOrDefault(candidate =>
                candidate.IsGenericType &&
                candidate.GetGenericTypeDefinition() == typeof(System.Collections.Generic.IEnumerable<>));

        if (collectionType is null)
            return false;

        elementType = collectionType.GetGenericArguments()[0];
        return true;
    }

    private static bool IsValidJsonNumber(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Number;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsNumericType(Type? type) =>
        type is not null && Type.GetTypeCode(type) is
            TypeCode.Byte or TypeCode.SByte or
            TypeCode.Int16 or TypeCode.UInt16 or
            TypeCode.Int32 or TypeCode.UInt32 or
            TypeCode.Int64 or TypeCode.UInt64 or
            TypeCode.Single or TypeCode.Double or TypeCode.Decimal;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
