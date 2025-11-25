using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Pulse.LibraryDomain.Projections;

public enum UserAction
{
    Reserved,
    CheckedOut,
    Returned
}
