using CyberNalar.Application.Abstractions;

namespace CyberNalar.Infrastructure.Events;

public sealed class DataChangeNotifier : IDataChangeNotifier
{
    public event EventHandler<DataChange>? Changed;

    public void Publish(DataChange change) => Changed?.Invoke(this, change);
}
