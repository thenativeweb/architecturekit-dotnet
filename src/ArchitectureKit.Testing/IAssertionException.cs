namespace ArchitectureKit.Testing;

// Marks an exception as a failed assertion for xUnit, which reports an exception whose type
// implements an interface of this name, from whatever namespace, as a failed assertion rather than
// as an error. Matching by name lets the package mark its exception without depending on xUnit,
// and the interface stays internal, since it is no part of what the package offers.
internal interface IAssertionException;
