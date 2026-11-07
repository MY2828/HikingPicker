using System.Windows.Input;
using HikingPicker.Models;

namespace HikingPicker.Desktop.ViewModels;

public sealed class CandidateViewModel
{
    public CandidateViewModel(HikeSpot spot, Action<string> remove)
    {
        Name = spot.Name;
        Detail = $"{spot.City} · {spot.Area} · {spot.LevelText} · {spot.Duration}";
        NavText = "导航：" + spot.NavPoint;
        RemoveCommand = new RelayCommand(_ => remove(spot.Name));
    }

    public string Name { get; }
    public string Detail { get; }
    public string NavText { get; }
    public ICommand RemoveCommand { get; }
}
