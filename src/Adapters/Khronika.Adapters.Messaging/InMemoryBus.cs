using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Khronika.Application.Ports;

namespace Khronika.Adapters.Messaging;

/// <summary>
/// Шина профілю lite: обмежений канал на тип повідомлення (backpressure — видавець чекає,
/// якщо черга заповнена). Один споживач на тип (конкурентні споживачі ділять потік).
/// </summary>
public sealed class InMemoryBus(int capacity = 1000) : IMessageBus
{
    private readonly ConcurrentDictionary<Type, object> _channels = new();

    public ValueTask PublishAsync<T>(T message, CancellationToken ct) where T : notnull =>
        Channel<T>().Writer.WriteAsync(message, ct);

    public async IAsyncEnumerable<T> SubscribeAsync<T>([EnumeratorCancellation] CancellationToken ct) where T : notnull
    {
        await foreach (var item in Channel<T>().Reader.ReadAllAsync(ct)) yield return item;
    }

    public int Pending<T>() where T : notnull => Channel<T>().Reader.Count;

    private Channel<T> Channel<T>() =>
        (Channel<T>)_channels.GetOrAdd(typeof(T), _ => System.Threading.Channels.Channel.CreateBounded<T>(
            new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = false }));
}
