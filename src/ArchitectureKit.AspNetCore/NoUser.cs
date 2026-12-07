namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The user type of an application that has no users, which is not the same as one whose users
/// are unknown.
/// </summary>
/// <remarks>
/// <see cref="HttpApiServiceCollectionExtensions.AddPublicHttpApi"/> registers it, so that every
/// request is served, and commands and queries receive it as their user.
/// </remarks>
public readonly record struct NoUser;
