namespace Joho.Site;

// AHA 0.1.1의 setting/rhino에서 옮긴 것: KeyControlState, VWorldKeyState, CredentialAccess(→ KeyAccess).

/// <summary>UI permissions only; this model never contains the credential itself.</summary>
public readonly record struct KeyControlState(
    bool InputEnabled, bool InputReadOnly, bool CanSave, bool CanDelete, bool CanValidate, bool CanReveal)
{
    public static KeyControlState From(bool known, bool stored, bool busy, bool hasInput)
    {
        if (!known || busy) return new(false, true, false, false, false, false);
        return new(true, stored, !stored, stored, stored || hasInput, stored || hasInput);
    }
}

public enum VWorldKeyStatus { Unknown, Missing, Registered, Validated, ValidationFailed }

/// <summary>Process-local status only. No credential, hash, or persistent value is retained.</summary>
public sealed class VWorldKeyStateTracker
{
    private readonly object gate = new();
    private VWorldKeyStatus state;
    private long revision;
    public event Action? Changed;
    public VWorldKeyStatus State { get { lock (gate) return state; } }
    public long Revision { get { lock (gate) return revision; } }

    public void Observe(bool registered)
    {
        bool changed;
        lock (gate)
        {
            var next = registered
                ? state is VWorldKeyStatus.Unknown or VWorldKeyStatus.Missing ? VWorldKeyStatus.Registered : state
                : VWorldKeyStatus.Missing;
            changed = next != state;
            if (changed) { state = next; revision++; }
        }
        if (changed) Notify();
    }

    public void Saved() => Replace(VWorldKeyStatus.Registered);
    public void Deleted() => Replace(VWorldKeyStatus.Missing);

    private void Replace(VWorldKeyStatus next)
    {
        lock (gate) { state = next; revision++; }
        Notify();
    }

    public bool ReportValidation(long validatedRevision, bool success)
    {
        bool changed;
        lock (gate)
        {
            if (revision != validatedRevision || state is VWorldKeyStatus.Unknown or VWorldKeyStatus.Missing) return false;
            var next = success ? VWorldKeyStatus.Validated : VWorldKeyStatus.ValidationFailed;
            changed = state != next;
            state = next;
        }
        if (changed) Notify();
        return true;
    }

    private void Notify()
    {
        // A UI observer must not turn a successful credential operation into a reported failure.
        foreach (Action observer in Changed?.GetInvocationList() ?? Array.Empty<Delegate>())
            try { observer(); } catch { }
    }
}

/// <summary>
/// 키의 저장소(읽기·쓰기·지우기)와 그 상태. 상태는 저장소의 일이 성공한 뒤에만 바뀐다. 키 자체는 들고 있지 않는다.
/// 사용자의 것은 VWorldKey.Keys 하나이고, 시험은 메모리 저장소를 준다.
/// </summary>
public sealed class KeyAccess(Func<string?> read, Action<string> write, Action delete)
{
    private readonly VWorldKeyStateTracker state = new();
    public VWorldKeyStatus State => state.State;
    public long Revision => state.Revision;
    public event Action? Changed { add => state.Changed += value; remove => state.Changed -= value; }

    /// <summary>저장된 키. 없으면 빈 글이다.</summary>
    public string Read()
    {
        var value = read() ?? "";
        state.Observe(value.Length > 0);
        return value;
    }

    public bool Contains() => Read().Length > 0;

    public void Save(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("저장할 VWorld KEY를 입력하세요.");
        write(value.Trim());
        state.Saved();
    }

    public void Delete() { delete(); state.Deleted(); }
    public bool ReportValidation(long revision, bool success) => state.ReportValidation(revision, success);
}
