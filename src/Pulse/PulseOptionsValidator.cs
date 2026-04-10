using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Pulse;

internal sealed class PulseOptionsValidator : IValidateOptions<PulseOptions>
{
    public ValidateOptionsResult Validate(string? name, PulseOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Source))
        {
            failures.Add($"{nameof(PulseOptions.Source)} must not be empty.");
        }

        var policy = options.ObservationRetryPolicy;
        var policyContext = new ValidationContext(policy);
        var policyResults = new List<ValidationResult>();
        if (!Validator.TryValidateObject(policy, policyContext, policyResults, validateAllProperties: true))
        {
            failures.AddRange(policyResults.Select(r => r.ErrorMessage ?? "Invalid ObservationRetryPolicy value."));
        }

        if (policy.MaxDelayInMs < policy.InitialDelayInMs)
        {
            failures.Add(
                $"{nameof(ObservationRetryPolicy.MaxDelayInMs)} must be greater than or equal to {nameof(ObservationRetryPolicy.InitialDelayInMs)}."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
