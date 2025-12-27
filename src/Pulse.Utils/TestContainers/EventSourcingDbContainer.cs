using System.Text;
using DotNet.Testcontainers.Builders;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using NSec.Cryptography;

namespace Pulse.Utils.TestContainers;

public class EventSourcingDbContainer : TestContainer<EventSourcingDbOptions>
{
    private readonly string _apiToken;
    private const string PrivateKeyFileName = "private-key.pem";
    private const string PublicKeyFileName = "public-key.pem";

    public EventSourcingDbContainer(
        IConfiguration configuration
    ) : base(configuration, "EventSourcingDb")
    {
        _apiToken = Options.ApiToken;
        Port = (ushort)Options.BaseUrl.Port;

        CreateKeyPairIfNotExists();

        Container = new ContainerBuilder()
            .WithImage("thenativeweb/eventsourcingdb:1.2.0")
            .WithPortBinding(Port, RandomizeHostPort)
            .WithResourceMapping(PrivateKeyFileName, "/")
            .WithCommand(
                "run",
                $"--api-token={_apiToken}",
                $"--http-port={Port}",
                "--data-directory-temporary",
                "--http-enabled",
                "--https-enabled=false",
                "--with-ui",
                $"--signing-key-file=/{PrivateKeyFileName}"
            )
            .WithWaitStrategy(
                Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request =>
                        request.ForPort(Port)
                            .ForPath("/api/v1/ping")
                    )
            )
            .WithCleanUp(true)
            .Build();
    }

    private static readonly Lock @lock = new();

    private static void CreateKeyPairIfNotExists()
    {
        lock (@lock)
        {
            if (Directory.Exists($"./{PrivateKeyFileName}") && Directory.Exists($"./{PublicKeyFileName}"))
            {
                return;
            }

            var key = Key.Create(
                SignatureAlgorithm.Ed25519,
                new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport }
            );

            new List<(KeyBlobFormat, string)>
            {
                (KeyBlobFormat.PkixPrivateKeyText, PrivateKeyFileName),
                (KeyBlobFormat.PkixPublicKeyText, PublicKeyFileName)
            }.ForEach(keyPart =>
                {
                    var keyBlog = key.Export(keyPart.Item1);
                    var keyString = Encoding.UTF8.GetString(keyBlog);
                    File.WriteAllText($"./{keyPart.Item2}", keyString);
                }
            );
        }
    }

    public Action<EventSourcingDbOptions> ConfigureOptions =>
        options =>
        {
            options.BaseUrl = new UriBuilder(options.BaseUrl) { Port = Container.GetMappedPublicPort(Port) }.Uri;
            options.ApiToken = _apiToken;
        };
}
