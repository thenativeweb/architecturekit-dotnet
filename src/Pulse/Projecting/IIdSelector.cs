using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

public delegate TId IdSelector<TId>(Event @event);
