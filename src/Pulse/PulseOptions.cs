using System.ComponentModel.DataAnnotations;
using Pulse.Store;

namespace Pulse;

public sealed class PulseOptions
{
  /// <summary>
  ///   The source property to be used when publishing events
  /// </summary>
  [Required]
  public required string Source { get; set; }

  /// <summary>
  ///   A common prefix prepended to all subjects
  /// </summary>
  public required string? SubjectPrefix { get; set; }
  
  /// <summary>
  ///   Path to the public key file to be used for event signature verification
  /// </summary>
  public required string? PublicKeyFilePath { get; set; }
  
  /// <summary>
  ///   How to verify event integrity
  /// </summary>
  public required EventVerificationPolicy EventVerificationPolicy { get; set; }
}
