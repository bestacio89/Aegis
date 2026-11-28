using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace Aegis.Wpf.Services.Configuration;

public sealed class ConfigurationStructuredEntry : INotifyPropertyChanged
{
    private string _key;
    private string _valueText;
    private Action<ConfigurationStructuredEntry>? _removeAction;
    private Action<ConfigurationStructuredEntry, int>? _moveAction;
    private bool _canMoveUp;
    private bool _canMoveDown;
    private readonly Type? _collectionElementType;

    internal ConfigurationStructuredEntry(
        string key,
        string valueText,
        Type valueType,
        bool isMappingEntry,
        bool isCollectionValue)
    {
        _key = key;
        _valueText = valueText;
        ValueType = valueType;
        IsMappingEntry = isMappingEntry;
        IsCollectionValue = isCollectionValue;
        RemoveCommand = new RelayCommand(() => _removeAction?.Invoke(this));
        MoveUpCommand = new RelayCommand(() => _moveAction?.Invoke(this, -1), () => CanMoveUp);
        MoveDownCommand = new RelayCommand(() => _moveAction?.Invoke(this, 1), () => CanMoveDown);
        CollectionValues = new ObservableCollection<ConfigurationCollectionValue>();
        CollectionValues.CollectionChanged += OnCollectionValuesChanged;
        AddCollectionValueCommand = new RelayCommand(AddCollectionValue, () => IsCollectionValue);

        var effectiveType = Nullable.GetUnderlyingType(valueType) ?? valueType;
        IsBoolean = effectiveType == typeof(bool);
        IsEnumeration = effectiveType.IsEnum;
        EnumOptions = IsEnumeration ? Enum.GetNames(effectiveType) : [];

        if (isCollectionValue && TryGetCollectionElementType(valueType, out var elementType))
            _collectionElementType = elementType;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal Type ValueType { get; }
    public bool IsMappingEntry { get; }
    public bool IsCollectionValue { get; }
    public bool IsBoolean { get; }
    public bool IsEnumeration { get; }
    public string[] EnumOptions { get; }
    public ObservableCollection<ConfigurationCollectionValue> CollectionValues { get; }
    public ICommand AddCollectionValueCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }

    public bool CanMoveUp => _canMoveUp;
    public bool CanMoveDown => _canMoveDown;

    public string Key
    {
        get => _key;
        set => SetField(ref _key, value);
    }

    public string ValueText
    {
        get => _valueText;
        set => SetField(ref _valueText, value);
    }

    public bool BooleanValue
    {
        get => bool.TryParse(ValueText, out var value) && value;
        set => ValueText = value ? "true" : "false";
    }

    public void AddCollectionValue()
    {
        if (!IsCollectionValue || _collectionElementType is null)
            return;

        AddCollectionValueCore(DefaultValue(_collectionElementType));
    }

    internal void InitializeCollectionValues(System.Collections.Generic.IEnumerable<string> values)
    {
        foreach (var value in values)
            AddCollectionValueCore(value);
    }

    internal void SetRemoveAction(Action<ConfigurationStructuredEntry> removeAction) =>
        _removeAction = removeAction;

    internal void SetMoveAction(Action<ConfigurationStructuredEntry, int> moveAction) =>
        _moveAction = moveAction;

    internal void SetMoveAvailability(bool canMoveUp, bool canMoveDown)
    {
        if (_canMoveUp != canMoveUp)
        {
            _canMoveUp = canMoveUp;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanMoveUp)));
            ((RelayCommand)MoveUpCommand).NotifyCanExecuteChanged();
        }

        if (_canMoveDown != canMoveDown)
        {
            _canMoveDown = canMoveDown;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanMoveDown)));
            ((RelayCommand)MoveDownCommand).NotifyCanExecuteChanged();
        }
    }

    private void AddCollectionValueCore(string value)
    {
        var child = new ConfigurationCollectionValue(
            value,
            _collectionElementType ?? typeof(string),
            RemoveCollectionValue,
            MoveCollectionValue);
        child.PropertyChanged += OnCollectionValuePropertyChanged;
        CollectionValues.Add(child);
    }

    private void RemoveCollectionValue(ConfigurationCollectionValue value)
    {
        value.PropertyChanged -= OnCollectionValuePropertyChanged;
        CollectionValues.Remove(value);
    }

    private void MoveCollectionValue(ConfigurationCollectionValue value, int offset)
    {
        var index = CollectionValues.IndexOf(value);
        var targetIndex = index + offset;
        if (index < 0 || targetIndex < 0 || targetIndex >= CollectionValues.Count)
            return;

        CollectionValues.Move(index, targetIndex);
    }

    private void OnCollectionValuesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        for (var index = 0; index < CollectionValues.Count; index++)
            CollectionValues[index].SetMoveAvailability(index > 0, index < CollectionValues.Count - 1);

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CollectionValues)));
    }

    private void OnCollectionValuePropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CollectionValues)));

    private static bool TryGetCollectionElementType(Type type, out Type? elementType)
    {
        elementType = null;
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

    private static string DefaultValue(Type type)
    {
        var effectiveType = Nullable.GetUnderlyingType(type) ?? type;
        if (effectiveType == typeof(bool))
            return "false";
        if (effectiveType.IsEnum)
            return Enum.GetNames(effectiveType).FirstOrDefault() ?? string.Empty;
        if (Type.GetTypeCode(effectiveType) is TypeCode.Byte or TypeCode.SByte or
            TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32 or
            TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal)
            return "0";
        return string.Empty;
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value))
            return false;

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        if (propertyName == nameof(ValueText))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BooleanValue)));
        return true;
    }
}
