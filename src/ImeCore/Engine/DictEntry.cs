namespace ImeCore.Engine;

/// <summary>One entry in the dictionary: word + frequency.</summary>
public readonly struct DictEntry
{
    public string Word { get; init; }
    public int Frequency { get; init; }
}