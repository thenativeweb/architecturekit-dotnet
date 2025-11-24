using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

public interface IProjector
{
    public Task Project(Event @event, CancellationToken cancellationToken);
}
