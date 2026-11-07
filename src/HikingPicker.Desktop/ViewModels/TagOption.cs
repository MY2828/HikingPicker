namespace HikingPicker.Desktop.ViewModels;

public sealed class TagOption : ViewModelBase
{
    private bool _isSelected;

    public TagOption(string name) => Name = name;

    public string Name { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }
}
