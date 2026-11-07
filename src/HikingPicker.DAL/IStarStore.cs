namespace HikingPicker.DAL;

public interface IStarStore
{
    IReadOnlyCollection<string> Load();
    void Save(IEnumerable<string> names);
}
