namespace UnityAsset.NET.IO
{
    /// <summary>Provides a byte position, length and positioning relative to the start, cursor or end.</summary>
    public interface ISeek
    {
        /// <summary>Current byte offset from the logical start. A reader permits positions from zero through Length.</summary>
        public long Position { get; set; }
        
        /// <summary>Length of the logical content in bytes.</summary>
        public long Length { get; }

        /// <summary>
        /// Moves by a byte offset from the selected origin. Offsets from the beginning must be nonnegative,
        /// and offsets from the end must be nonpositive. A rejected seek leaves a reader's position unchanged.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Invalid origin, offset or destination.</exception>
        /// <exception cref="OverflowException">An offset relative to the cursor overflows a signed 64-bit position.</exception>
        public void Seek(long offset, SeekOrigin origin = SeekOrigin.Begin)
        {
            switch (origin)
            {
                case SeekOrigin.Begin:
                {
                    if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
                    Position = offset;
                    break;
                }
                case SeekOrigin.Current:
                {
                    Position = checked(Position + offset);
                    break;
                }
                case SeekOrigin.End:
                {
                    if (offset > 0) throw new ArgumentOutOfRangeException(nameof(offset));
                    Position = Length + offset;
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(origin));
            }
        }
    }
}