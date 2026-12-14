namespace RoboClerk.Server.Services.Projects
{
    /// <summary>
    /// Serializes operations on each project's mutable documents and configuration.
    /// The lock only protects membership and handoff. No project work or disposal runs under it.
    /// </summary>
    internal sealed class ProjectSessionStore : IDisposable
    {
        private readonly Lock sync = new();
        private readonly Dictionary<string, Session> sessions = new();
        private bool disposed;

        internal sealed record Location(string Drive, string Path);

        internal sealed class Session(string id, Location location) : IDisposable
        {
            public string Id { get; } = id;
            public Location Storage { get; } = location;
            public bool Busy { get; set; }
            public bool Closed { get; set; }
            public Queue<TaskCompletionSource<Lease>> Waiting { get; } = new();
            public IFileProviderPlugin? SharePoint { get; set; }
            public ProjectContext? Current { get; set; }

            public void Dispose()
            {
                // The initialized SharePoint plugin is shared by all versions of this project.
                Current?.Dispose();
                ProjectContext.DisposeResource(SharePoint);
            }
        }

        /// <summary>Exclusive access to one session, including across asynchronous file operations.</summary>
        internal sealed class Lease(ProjectSessionStore store, Session session) : IDisposable
        {
            private bool released;
            public string ProjectId => session.Id;
            public ProjectContext Project => session.Current ?? throw NotLoaded();
            public bool IsLoaded => session.Current != null;
            public bool IsActive
            {
                get { lock (store.sync) return !session.Closed; }
            }

            public void OwnSharePointProvider(IFileProviderPlugin provider) => session.SharePoint = provider;

            // A completed load or refresh must never publish into a session closed during I/O.
            public bool TryPublish(ProjectContext next)
            {
                ProjectContext? previous;
                lock (store.sync)
                {
                    if (session.Closed)
                        return false;

                    previous = session.Current;
                    next.LastUpdated = DateTime.UtcNow;
                    session.Current = next;
                }
                previous?.Dispose();
                return true;
            }

            public void Dispose()
            {
                if (!released)
                {
                    released = true;
                    store.Release(session);
                }
            }
        }

        private static ArgumentException NotLoaded() => new("SharePoint project not loaded");

        public bool IsLoaded(string projectId)
        {
            lock (sync)
                return sessions.TryGetValue(projectId, out var session) && session.Current != null;
        }

        public async Task<T> ExecuteAsync<T>(string projectId, Func<ProjectContext, T> operation)
        {
            using var lease = await AcquireAsync(projectId);
            return operation(lease.Project);
        }

        public async Task<T> ExecuteAsync<T>(string projectId, Func<ProjectContext, Task<T>> operation)
        {
            using var lease = await AcquireAsync(projectId);
            // Keep the current version alive until the asynchronous operation has actually finished.
            return await operation(lease.Project);
        }

        // Only operations that can publish a new version need direct access to the lease.
        public Task<Lease> AcquireAsync(string projectId, CancellationToken cancellationToken = default) =>
            AcquireAsync(projectId, null, false, cancellationToken);

        public Task<Lease> AcquireForLoadAsync(string id, string drive, string path, bool explicitId) =>
            AcquireAsync(id, new Location(drive, ProjectPaths.NormalizePath(path).ToUpperInvariant()), explicitId, default);

        private Task<Lease> AcquireAsync(string projectId, Location? location, bool explicitId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (sync)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                sessions.TryGetValue(projectId, out var session);
                if (location == null && session?.Current == null)
                    throw NotLoaded();
                if (location != null)
                {
                    // Reserve the canonical location before initialization. Equivalent paths join
                    // the first queue, even when a legacy hash differs due to a trailing slash.
                    if (session != null && session.Storage != location)
                        throw new ArgumentException("Project ID is already bound to another storage location.");
                    session ??= sessions.Values.FirstOrDefault(s => s.Storage == location);
                    if (explicitId && session != null && session.Id != projectId)
                        throw new ArgumentException("This project location is already loaded under another ID.");
                }

                if (session == null)
                {
                    session = new Session(projectId, location!);
                    sessions.Add(projectId, session);
                }

                if (!session.Busy)
                {
                    session.Busy = true;
                    return Task.FromResult(new Lease(this, session));
                }

                var waiter = new TaskCompletionSource<Lease>(TaskCreationOptions.RunContinuationsAsynchronously);
                session.Waiting.Enqueue(waiter);
                return cancellationToken.CanBeCanceled ? WaitForLease(waiter, cancellationToken) : waiter.Task;
            }
        }

        private static async Task<Lease> WaitForLease(TaskCompletionSource<Lease> waiter, CancellationToken token)
        {
            using var registration = token.Register(() => waiter.TrySetCanceled(token));
            return await waiter.Task.ConfigureAwait(false);
        }

        private void Release(Session session)
        {
            lock (sync)
            {
                // Abandon failed initial loads so a later request can start from scratch.
                if (!session.Closed && session.Current == null)
                {
                    sessions.Remove(session.Id);
                    Close(session);
                }
                if (!session.Closed)
                {
                    while (session.Waiting.TryDequeue(out var waiter))
                        if (waiter.TrySetResult(new Lease(this, session)))
                            return;
                    session.Busy = false;
                    return;
                }
            }
            session.Dispose();
        }

        private static void Close(Session session)
        {
            session.Closed = true;
            while (session.Waiting.TryDequeue(out var waiter))
                waiter.TrySetException(NotLoaded());
        }

        public void Unload(string projectId)
        {
            Session? session;
            lock (sync)
            {
                if (!sessions.Remove(projectId, out session))
                    return;

                Close(session);
                if (session.Busy)
                    return; // The outstanding lease will dispose it on release.
            }
            session.Dispose();
        }

        public void Dispose()
        {
            List<Session> idle = new();
            lock (sync)
            {
                disposed = true;
                foreach (var session in sessions.Values)
                {
                    Close(session);
                    if (!session.Busy)
                        idle.Add(session);
                }
                sessions.Clear();
            }
            foreach (var session in idle)
                session.Dispose();
        }
    }
}
