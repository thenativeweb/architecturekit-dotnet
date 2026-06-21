namespace EventSourcingKit;

public interface IUnique<TId>
{
    public TId Id { get; }
}
