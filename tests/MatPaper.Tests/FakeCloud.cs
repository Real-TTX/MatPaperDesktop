using System.Net;
using System.Net.Http.Json;
using MatCloud.Contract;
using MatCloud.Contract.Backups;
using MatCloud.Contract.Mail;

namespace MatPaper.Tests;

/// <summary>
/// MatCloud in memory, after the rules of <see cref="CloudContract"/> and <see cref="SyncContract"/>: the sign-in with a
/// password and in the browser (a code that a test approves or denies), the account, and the general sync of MatPaper – one
/// revision counter, tombstones, the last writer wins by UpdatedAt (a delete too). Enough to test the desktop side.
/// </summary>
internal sealed class FakeCloud : HttpMessageHandler
{
    public const string UserName = "anna";
    public const string DisplayName = "Anna Berger";
    public const string Password = "geheim-123";

    private readonly object _gate = new();
    private readonly Dictionary<string, (long Id, string Name)> _devices = [];
    private readonly Dictionary<string, Link> _links = [];
    private long _revision;
    private long _lastDeviceId;

    /// <summary>Every item of the account by collection and key (tombstones included).</summary>
    public Dictionary<(string Collection, string Key), SyncItemDto> Items { get; } = [];

    /// <summary>The user agents of every request (the cloud shows the version with the device).</summary>
    public List<string> UserAgents { get; } = [];

    /// <summary>The administrator switched MatPaper off: every call of a device answers 403.</summary>
    public bool IsAppSwitchedOff { get; set; }

    /// <summary>What the cloud says about mail (default: it can send).</summary>
    public MailStatus MailStatus { get; set; } = new(true, "cloud@example.com", MailContract.MaxRecipients, MailContract.MaxMessageBytes, 200, 0);

    /// <summary>The mail server refuses every mail with these words (502).</summary>
    public string? RefuseMail { get; set; }

    /// <summary>The mails the cloud sent.</summary>
    public List<MailMessage> SentMails { get; } = [];

    /// <summary>The backups of the account: what describes them, the device that sent them and their bytes.</summary>
    public List<(BackupInfo Info, long DeviceId, byte[] Bytes)> Backups { get; } = [];

    /// <summary>A download comes with a byte too many (the check of the SHA-256).</summary>
    public bool CorruptDownloads { get; set; }

    public long Revision => _revision;

    /// <summary>The live items of a collection as the cloud has them.</summary>
    public List<SyncItemDto> Live(string collection)
    {
        lock (_gate)
        {
            return Items.Values.Where(item => item.Collection == collection && !item.IsDeleted).ToList();
        }
    }

    /// <summary>The code of the last sign-in started in the browser.</summary>
    public string? LastCode
    {
        get
        {
            lock (_gate)
            {
                return _links.Values.LastOrDefault()?.Code;
            }
        }
    }

    /// <summary>The person confirms the code in the browser (signed in as <see cref="UserName"/>).</summary>
    public void Approve(string code) => SetLinkState(code, DeviceLinkState.Approved);

    /// <summary>ThixLauncher on this computer asks for a sign-in of MatPaper (already confirmed); returns the poll token it leaves for MatPaper.</summary>
    public string LeaveHandoff(string deviceName)
    {
        lock (_gate)
        {
            var link = new Link("HAND-OVER", deviceName, Guid.NewGuid().ToString("D")) { State = DeviceLinkState.Approved };
            _links[link.PollToken] = link;
            return link.PollToken;
        }
    }

    /// <summary>The person refuses the code in the browser.</summary>
    public void Deny(string code) => SetLinkState(code, DeviceLinkState.Denied);

    /// <summary>Every device was removed in the browser: their tokens answer 401 from now on.</summary>
    public void RemoveAllDevices()
    {
        lock (_gate)
        {
            _devices.Clear();
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        lock (_gate)
        {
            UserAgents.Add(request.Headers.UserAgent.ToString());
        }

        if (!request.Headers.TryGetValues(CloudContract.ProtocolHeader, out var protocol) || protocol.Single() != "1")
        {
            return Json(HttpStatusCode.BadRequest, new ApiError("Protokoll fehlt."));
        }

        switch (path)
        {
            case CloudContract.DeviceLogin:
            {
                var login = (await request.Content!.ReadFromJsonAsync<DeviceLoginRequest>(CloudContract.Json, cancellationToken))!;
                if (login.App != CloudApps.Paper)
                {
                    return Json(HttpStatusCode.BadRequest, new ApiError("Unbekannte App.", "app"));
                }

                return login.UserName != UserName || login.Password != Password
                    ? Json(HttpStatusCode.Unauthorized, new ApiError("Benutzername oder Passwort stimmen nicht."))
                    : Json(HttpStatusCode.OK, NewDevice(login.DeviceName));
            }

            case CloudContract.DeviceLink:
            {
                var start = (await request.Content!.ReadFromJsonAsync<DeviceLinkRequest>(CloudContract.Json, cancellationToken))!;
                lock (_gate)
                {
                    var code = $"CODE-{_links.Count + 1:D4}";
                    var link = new Link(code, start.DeviceName, Guid.NewGuid().ToString("D"));
                    _links[link.PollToken] = link;
                    var baseUrl = request.RequestUri.GetLeftPart(UriPartial.Authority);
                    return Json(HttpStatusCode.OK, new DeviceLinkStart(code, $"{baseUrl}{CloudContract.ConnectPage}?code={code}", link.PollToken, 600, 1));
                }
            }

            case CloudContract.DeviceLinkPoll:
            {
                var poll = (await request.Content!.ReadFromJsonAsync<DeviceLinkPollRequest>(CloudContract.Json, cancellationToken))!;
                lock (_gate)
                {
                    if (!_links.TryGetValue(poll.PollToken, out var link) || link.IsFetched)
                    {
                        return Json(HttpStatusCode.OK, new DeviceLinkPollResponse(DeviceLinkState.Expired));
                    }

                    if (link.State != DeviceLinkState.Approved)
                    {
                        return Json(HttpStatusCode.OK, new DeviceLinkPollResponse(link.State));
                    }

                    link.IsFetched = true;
                    return Json(HttpStatusCode.OK, new DeviceLinkPollResponse(DeviceLinkState.Approved, NewDevice(link.DeviceName)));
                }
            }
        }

        (long Id, string Name) device;
        lock (_gate)
        {
            var token = request.Headers.Authorization?.Parameter;
            if (token is null || !_devices.TryGetValue(token, out device))
            {
                return Json(HttpStatusCode.Unauthorized, new ApiError("Dieses Gerät ist nicht (mehr) angemeldet."));
            }

            if (IsAppSwitchedOff)
            {
                return Json(HttpStatusCode.Forbidden, new ApiError("MatPaper ist in dieser Cloud ausgeschaltet."));
            }

            if (path == CloudContract.DeviceLogout)
            {
                _devices.Remove(token);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        }

        switch (path)
        {
            case CloudContract.Account:
                return Json(HttpStatusCode.OK, new AccountInfo(UserName, DisplayName, device.Name, CloudApps.Paper, "test"));

            case SyncContract.Wait:
                lock (_gate)
                {
                    return Json(HttpStatusCode.OK, new WaitResult(_revision));
                }

            case SyncContract.Changes:
            {
                var since = long.Parse(query["since"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
                var limit = Math.Clamp(int.Parse(query["limit"] ?? "100", System.Globalization.CultureInfo.InvariantCulture), 1, SyncContract.MaxBatchSize);
                lock (_gate)
                {
                    var newer = Items.Values.Where(item => item.Revision > since).OrderBy(item => item.Revision).ToList();
                    var items = newer.Take(limit).ToList();
                    return Json(HttpStatusCode.OK, new SyncChangeSet(items, items.Count > 0 ? items[^1].Revision : since, newer.Count > limit));
                }
            }

            case SyncContract.Push:
            {
                var push = (await request.Content!.ReadFromJsonAsync<SyncPushRequest>(CloudContract.Json, cancellationToken))!;
                if (Validate(push) is { } problem)
                {
                    return Json(HttpStatusCode.BadRequest, problem);
                }

                lock (_gate)
                {
                    var results = new List<SyncPushResult>();
                    foreach (var item in push.Items)
                    {
                        if (Items.TryGetValue((item.Collection, item.Key), out var current) && current.UpdatedAt > item.UpdatedAt)
                        {
                            results.Add(new SyncPushResult(item.Collection, item.Key, current.Revision, false, current));
                            continue;
                        }

                        var stored = item with
                        {
                            Data = item.IsDeleted ? null : item.Data,
                            ContentHash = item.IsDeleted ? null : item.ContentHash,
                            Source = device.Name,
                            Revision = ++_revision,
                        };
                        Items[(item.Collection, item.Key)] = stored;
                        results.Add(new SyncPushResult(item.Collection, item.Key, stored.Revision, true));
                    }

                    return Json(HttpStatusCode.OK, new SyncPushResponse(results, _revision));
                }
            }

            case MailContract.Status:
                lock (_gate)
                {
                    return Json(HttpStatusCode.OK, MailStatus);
                }

            case MailContract.Send:
            {
                var mail = (await request.Content!.ReadFromJsonAsync<MailMessage>(CloudContract.Json, cancellationToken))!;
                lock (_gate)
                {
                    if (!MailStatus.Available)
                    {
                        return Json(HttpStatusCode.ServiceUnavailable, new ApiError("Diese MatCloud versendet keine Mails."));
                    }

                    if (RefuseMail is { } refusal)
                    {
                        return Json(HttpStatusCode.BadGateway, new ApiError(refusal));
                    }

                    SentMails.Add(mail);
                    return Json(HttpStatusCode.OK, new MailSent(SentMails.Count, DateTimeOffset.UtcNow));
                }
            }

            case BackupContract.List when request.Method == HttpMethod.Get:
                lock (_gate)
                {
                    var items = Backups.OrderByDescending(b => b.Info.CreatedAt).Select(b => b.Info with { OwnDevice = b.DeviceId == device.Id }).ToList();
                    return Json(HttpStatusCode.OK, new BackupList(items, Backups.Sum(b => b.Info.Size), null, BackupContract.DefaultKeep));
                }

            case not null when path.StartsWith(BackupContract.List + "/", StringComparison.Ordinal):
            {
                var last = Uri.UnescapeDataString(path[(BackupContract.List.Length + 1)..]);
                if (request.Method == HttpMethod.Put)
                {
                    var bytes = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                    var keep = int.Parse(query["keep"] ?? "10", System.Globalization.CultureInfo.InvariantCulture);
                    lock (_gate)
                    {
                        var info = new BackupInfo(Guid.NewGuid().ToString("N"), last, bytes.Length, DateTimeOffset.UtcNow.AddTicks(Backups.Count), device.Name,
                            query["encrypted"] == "true", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), true);
                        Backups.Add((info, device.Id, bytes));
                        foreach (var old in Backups.Where(b => b.DeviceId == device.Id).OrderByDescending(b => b.Info.CreatedAt).Skip(keep).ToList())
                        {
                            Backups.Remove(old);
                        }

                        return Json(HttpStatusCode.Created, info);
                    }
                }

                lock (_gate)
                {
                    var found = Backups.FirstOrDefault(b => b.Info.Id == last);
                    if (found.Info is null)
                    {
                        return Json(HttpStatusCode.NotFound, new ApiError("Diese Sicherung gibt es nicht (mehr)."));
                    }

                    if (request.Method == HttpMethod.Delete)
                    {
                        Backups.Remove(found);
                        return new HttpResponseMessage(HttpStatusCode.NoContent);
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(CorruptDownloads ? [.. found.Bytes, 0] : found.Bytes) };
                }
            }

            default:
                return Json(HttpStatusCode.NotFound, new ApiError("Nicht gefunden."));
        }
    }

    private static ApiError? Validate(SyncPushRequest push)
    {
        if (push.Items.Count > SyncContract.MaxBatchSize)
        {
            return new ApiError("Zu viele Einträge.", "items");
        }

        for (var i = 0; i < push.Items.Count; i++)
        {
            var item = push.Items[i];
            if (!SyncContract.IsValidCollection(item.Collection) || !SyncContract.IsValidKey(item.Key))
            {
                return new ApiError("Sammlung oder Schlüssel ungültig.", $"items[{i}].key");
            }

            if ((!item.IsDeleted && item.Data is null) || item.Data?.Length > SyncContract.MaxDataLength)
            {
                return new ApiError("Inhalt fehlt oder ist zu groß.", $"items[{i}].data");
            }
        }

        return push.Items.GroupBy(item => (item.Collection, item.Key)).Any(group => group.Count() > 1) ? new ApiError("Doppelt.", "items") : null;
    }

    private DeviceLoginResponse NewDevice(string deviceName)
    {
        lock (_gate)
        {
            var token = Guid.NewGuid().ToString("N");
            var id = ++_lastDeviceId;
            _devices[token] = (id, deviceName);
            return new DeviceLoginResponse(token, id, new AccountInfo(UserName, DisplayName, deviceName, CloudApps.Paper, "test"));
        }
    }

    private void SetLinkState(string code, DeviceLinkState state)
    {
        lock (_gate)
        {
            _links.Values.Single(link => link.Code == code).State = state;
        }
    }

    private static HttpResponseMessage Json<T>(HttpStatusCode status, T body) =>
        new(status) { Content = JsonContent.Create(body, options: CloudContract.Json) };

    private sealed class Link(string code, string deviceName, string pollToken)
    {
        public string Code { get; } = code;

        public string DeviceName { get; } = deviceName;

        public string PollToken { get; } = pollToken;

        public DeviceLinkState State { get; set; } = DeviceLinkState.Pending;

        public bool IsFetched { get; set; }
    }
}
