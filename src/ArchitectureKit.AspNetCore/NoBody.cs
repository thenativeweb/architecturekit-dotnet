namespace ArchitectureKit.AspNetCore;

/// <summary>
/// The request type of a command or a query that takes no body, since everything it needs comes
/// from the path, a header, or the user, such as <c>POST /books/{id}/return</c>.
/// </summary>
/// <remarks>
/// <para>
/// Such a request requires no Content-Type, and its body has to be empty, or <c>{}</c>, which a
/// caller may send out of habit. Any other body is a <see cref="MalformedRequestException"/>, and
/// one of more than <see cref="HttpApi.MaxRequestBody"/> bytes is still a
/// <see cref="RequestTooLargeException"/>.
/// </para>
/// <para>
/// Requiring JSON is what keeps a browser from sending a command from another site without asking
/// the server first, since a form cannot send JSON. A request without a body cannot rely on that,
/// so it is checked first where it comes from. A request that a browser sends from another origin,
/// which <c>Sec-Fetch-Site</c> says, or without it, an <c>Origin</c> whose host differs from
/// <c>Host</c>, is a <see cref="ForbiddenException"/>, before its body is looked at. A request
/// from the same origin passes, and so does one without these headers, such as one of curl or of
/// another server. So a browser frontend on another origin than the API cannot send a command
/// without a body for now. Behind a proxy, the host is the one that <c>UseForwardedHeaders</c> of
/// the application sets.
/// </para>
/// <para>
/// The check lets a request with <c>GET</c>, <c>HEAD</c>, <c>OPTIONS</c>, or <c>QUERY</c> pass
/// from any origin, since these methods must not change anything. A browser sends <c>QUERY</c>
/// from another origin only once CORS allows it, so a browser frontend on another origin can ask a
/// query without a body, as it can ask one with a body. A handler of your own that answers a query
/// with <c>GET</c>, such as a download, passes from any origin, which is fine, since it changes
/// nothing.
/// </para>
/// </remarks>
public readonly record struct NoBody;
