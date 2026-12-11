namespace ArchitectureKit.DependencyInjection;

/// <summary>
/// The options of the store that
/// <see cref="ServiceCollectionExtensions.AddArchitectureKit(Microsoft.Extensions.DependencyInjection.IServiceCollection, Microsoft.Extensions.Configuration.IConfiguration, System.Action{ArchitectureKitOptions})"/>
/// registers, which are bound from the section <c>ArchitectureKit</c> of the configuration.
/// </summary>
public class ArchitectureKitOptions : StoreOptions
{
    /// <summary>
    /// Gets or sets the source of the events the store writes, such as
    /// <c>https://library.example.com</c>.
    /// </summary>
    public required string Source { get; set; }
}
