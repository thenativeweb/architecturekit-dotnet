using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Pulse.LibraryDomain;

public enum BookState
{
    Available,
    Reserved,
    CheckedOut,
    Lost
}
