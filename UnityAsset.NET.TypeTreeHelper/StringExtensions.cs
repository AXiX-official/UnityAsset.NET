namespace UnityAsset.NET.TypeTreeHelper;

public static class StringExtensions
{
    /// <summary>
    /// get a deterministic hash code for a string, <see cref="System.String.GetHashCode()"/>
    /// uses a random seed thus is not deterministic.
    /// </summary>
    /// <param name="str"></param>
    /// <returns></returns>
    public static int GetDeterministicHashCode(this string str)
    {
        unchecked
        {
            int hash = 17;
            foreach (char c in str)
            {
                hash = hash * 31 + c;
            }
            return hash;
        }
    }
}