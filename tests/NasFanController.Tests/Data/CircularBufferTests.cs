namespace NasFanController.Tests.Data;

public class CircularBufferTests
{
    [Fact]
    public void EmptyBuffer_GetAll_ReturnsEmptyArray()
    {
        var buffer = new CircularBuffer<int>(10);

        var result = buffer.GetAll();

        Assert.Empty(result);
    }

    [Fact]
    public void EmptyBuffer_Count_IsZero()
    {
        var buffer = new CircularBuffer<int>(10);

        Assert.Equal(0, buffer.Count);
    }

    [Fact]
    public void AddSingleItem_GetAll_ReturnsSingleItem()
    {
        var buffer = new CircularBuffer<int>(10);
        buffer.Add(42);

        var result = buffer.GetAll();

        Assert.Single(result);
        Assert.Equal(42, result[0]);
    }

    [Fact]
    public void AddSingleItem_Count_IsOne()
    {
        var buffer = new CircularBuffer<int>(10);
        buffer.Add(42);

        Assert.Equal(1, buffer.Count);
    }

    [Fact]
    public void AddThreeItems_GetAll_ReturnsAllInInsertionOrder()
    {
        var buffer = new CircularBuffer<int>(10);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);

        var result = buffer.GetAll();

        Assert.Equal(3, result.Length);
        Assert.Equal(1, result[0]);
        Assert.Equal(2, result[1]);
        Assert.Equal(3, result[2]);
    }

    [Fact]
    public void FillToExactCapacity_CountEqualsCapacity()
    {
        var buffer = new CircularBuffer<int>(100);
        for (int i = 0; i < 100; i++)
            buffer.Add(i);

        Assert.Equal(100, buffer.Count);
    }

    [Fact]
    public void FillToExactCapacity_GetAll_ReturnsAllItemsOldestFirst()
    {
        var buffer = new CircularBuffer<int>(100);
        for (int i = 0; i < 100; i++)
            buffer.Add(i);

        var result = buffer.GetAll();

        Assert.Equal(100, result.Length);
        for (int i = 0; i < 100; i++)
            Assert.Equal(i, result[i]);
    }

    [Fact]
    public void Add101ItemsToCapacity100_CountIs100()
    {
        var buffer = new CircularBuffer<int>(100);
        for (int i = 0; i < 101; i++)
            buffer.Add(i);

        Assert.Equal(100, buffer.Count);
    }

    [Fact]
    public void Add101ItemsToCapacity100_FirstItemDiscarded()
    {
        var buffer = new CircularBuffer<int>(100);
        for (int i = 0; i < 101; i++)
            buffer.Add(i);

        var result = buffer.GetAll();

        // item 0 (first added) should have been discarded
        Assert.Equal(1, result[0]);
        Assert.Equal(100, result[99]);
    }

    [Fact]
    public void OverflowByN_FirstNItemsDiscarded()
    {
        const int capacity = 100;
        const int overflow = 5;
        var buffer = new CircularBuffer<int>(capacity);
        for (int i = 0; i < capacity + overflow; i++)
            buffer.Add(i);

        var result = buffer.GetAll();

        Assert.Equal(capacity, result.Length);
        // First overflow items (0..overflow-1) discarded; remaining start at index 'overflow'
        Assert.Equal(overflow, result[0]);
        Assert.Equal(capacity + overflow - 1, result[capacity - 1]);
    }

    [Fact]
    public void Capacity_ReturnsConstructorValue()
    {
        var buffer = new CircularBuffer<int>(100);

        Assert.Equal(100, buffer.Capacity);
    }

    [Fact]
    public void GetAll_ReturnsSnapshotNotReference()
    {
        var buffer = new CircularBuffer<int>(10);
        buffer.Add(1);
        var snapshot = buffer.GetAll();

        buffer.Add(2);

        // The earlier snapshot should not have changed
        Assert.Single(snapshot);
    }
}
