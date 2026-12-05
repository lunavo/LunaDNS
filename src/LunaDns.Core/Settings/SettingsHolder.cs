namespace LunaDns.Core.Settings;

/// <summary>
/// settings.json của daemon macOS, dùng chung giữa Engine (DoH, tuning lúc khởi động dịch vụ) và DaemonCommands
/// (set-domains, set-tuning), để lệnh này không ghi đè trường của lệnh kia. Nạp một lần lúc tạo.
/// E4: daemon phục vụ song song, nên mọi lượt đọc-sửa-ghi phải đi qua <see cref="Update"/> hoặc giữ <see cref="LockAsync"/>
/// suốt lượt (set-tuning: đặt tạm, áp, lưu). Đọc <see cref="Current"/> không cần khoá (dịch vụ đọc trong cổng FeatureSet).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "SemaphoreSlim only allocates a handle when AvailableWaitHandle is read; the holder lives as long as the daemon.")]
public sealed class SettingsHolder
{
    private readonly JsonFileSettingsStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile AppSettings _current;

    public SettingsHolder(JsonFileSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _current = store.Load();
        DroppedDomains = store.DroppedDomains;
    }

    /// <summary>Đặt tạm (chưa ghi file) để dịch vụ khởi động lại đọc giá trị mới; Save mới ghi. Chỉ gọi khi đang giữ khoá.</summary>
    public AppSettings Current
    {
        get => _current;
        set => _current = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Số dòng tên miền bị bỏ lúc nạp (để log).</summary>
    public int DroppedDomains { get; }

    /// <summary>Ghi file rồi mới đổi Current; ghi lỗi thì ném và Current giữ nguyên. Chỉ gọi khi đang giữ khoá (hoặc dùng Update).</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _store.Save(settings);
        _current = settings;
    }

    /// <summary>
    /// Giữ khoá cho một lượt đọc-sửa-ghi dài (có await). Không gọi <see cref="Update"/> khi đang giữ: khoá không vào lại được.
    /// </summary>
    public async Task<IDisposable> LockAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    /// <summary>Đọc bản mới nhất, đổi, ghi file trong khoá. Không đổi gì thì không ghi. Ghi lỗi thì ném và Current giữ nguyên.</summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        _gate.Wait();
        try
        {
            var current = _current;
            var next = change(current);
            if (next != current) Save(next);
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) gate.Release();
        }
    }
}
