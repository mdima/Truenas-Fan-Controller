namespace NasFanController.Data;

/// <summary>
/// Fixed-capacity array-backed ring buffer. Thread-safe for concurrent reads and a single writer.
/// </summary>
public sealed class CircularBuffer<T>
{
    private readonly T[] _buffer;
    private int _head;   // index of the next write position
    private int _count;  // number of valid entries
    private readonly object _lock = new();

    public CircularBuffer(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be greater than zero.");
        _buffer = new T[capacity];
    }

    /// <summary>Adds an item to the buffer. Discards the oldest entry when at capacity.</summary>
    public void Add(T item)
    {
        lock (_lock)
        {
            _buffer[_head] = item;
            _head = (_head + 1) % _buffer.Length;
            if (_count < _buffer.Length) _count++;
        }
    }

    /// <summary>Returns a point-in-time snapshot of all valid entries, oldest first.</summary>
    public T[] GetAll()
    {
        lock (_lock)
        {
            if (_count == 0) return Array.Empty<T>();
            var result = new T[_count];
            // Oldest entry is at (_head - _count + Length) % Length
            var start = (_head - _count + _buffer.Length) % _buffer.Length;
            for (int i = 0; i < _count; i++)
                result[i] = _buffer[(start + i) % _buffer.Length];
            return result;
        }
    }

    /// <summary>Returns the number of items currently in the buffer.</summary>
    public int Count
    {
        get { lock (_lock) return _count; }
    }

    /// <summary>Returns the maximum number of items the buffer can hold.</summary>
    public int Capacity => _buffer.Length;
}
