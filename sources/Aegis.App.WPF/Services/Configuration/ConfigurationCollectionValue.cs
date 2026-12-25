using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace Aegis.Wpf.Services.Configuration;

public sealed class ConfigurationCollectionValue : INotifyPropertyChanged
{
    private string _valueText;
    private readonly Action<ConfigurationCollectionValue> _removeAction;
    private readonly Action<ConfigurationCollectionValue, int> _moveAction;
    private bool _canMoveUp;
    private bool _canMoveDown;

    internal ConfigurationCollectionValue(
        string valueText,
        Type valueType,
        Action<ConfigurationCollectionValue> removeAction,
        Action<ConfigurationCollectionValue, int> moveAction)
    {
        _valueText = valueText;
        ValueType = valueType;
        _removeAction = removeAction;
        _moveAction = moveAction;

        var effectiveType = Nullable.GetUnderlyingType(valueType) ?? valueType;
        IsBoolean = effectiveType == typeof(bool);
        IsEnumeration = effectiveType.IsEnum;
        EnumOptions = IsEnumeration ? Enum.GetNames(effectiveType) : [];

        RemoveCommand = new RelayCommand(() => _removeAction(this));
        MoveUpCommand = new RelayCommand(() => _moveAction(this, -1), () => CanMoveUp);
        MoveDownCommand = new RelayCommand(() => _moveAction(this, 1), () => CanMoveDown);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal Type ValueType { get; }
    public bool IsBoolean { get; }
    public bool IsEnumeration { get; }
    public string[] EnumOptions { get; }
    public ICommand RemoveCommand { get; }
    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public bool CanMoveUp => _canMoveUp;
    public bool CanMoveDown => _canMoveDown;

    public string ValueText
    {
        get => _valueText;
        set
        {
            if (_valueText == value)
                return;

            _valueText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BooleanValue)));
        }
    }

    public bool BooleanValue
    {
        get => bool.TryParse(ValueText, out var value) && value;
        set => ValueText = value ? "true" : "false";
    }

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
}
