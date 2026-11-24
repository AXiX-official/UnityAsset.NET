namespace UnityAsset.NET.Extensions;

public static class ListExtension
{
    public static IEnumerable<(T Item, int Index)> WithIndex<T>(this List<T> self)
    {
        var len = self.Count;
        int index = 0;
        while (index < len)
        {
            yield return (self[index], index);
            index++;
        }
    }
}