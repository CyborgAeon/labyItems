namespace labyItems.Models.Controls;

public sealed class DictionarySelectionChangedEventArgs : EventArgs
{
    public int OldIndex { get; }
    public int NewIndex { get; }
    public string Key { get; }
    public int Value { get; }

    public DictionarySelectionChangedEventArgs(
        int oldIndex,
        int newIndex,
        string key,
        int value
    )
    {
        OldIndex = oldIndex;
        NewIndex = newIndex;
        Key = key;
        Value = value;
    }
}
