using Eto.Drawing;
using Eto.Forms;
using Joho.UI;

namespace Joho.Site;

/// <summary>
/// VWorld KEY 구역. 원본(AHA의 SettingPanel)에서 키 부분을 옮겼다: 저장된 키가 점으로 들어가 보이고, 'KEY 보기'를 켜면 실제 키가 보인다.
/// 저장된 키가 있으면 칸은 읽기만 된다. 바꾸려면 지우고 새로 넣는다. 저장소(keys)와 검증(validate)은 밖에서 받는다.
/// </summary>
internal sealed class KeySection : Panel
{
    private readonly KeyAccess keys;
    private readonly Func<string, CancellationToken, Task<bool>> validate;
    private readonly PasswordBox maskedKey = new();
    private readonly TextBox visibleKey = new();
    private readonly Panel keyInput = new();
    private readonly CheckBox showKey = new() { Text = "KEY 보기", Font = new Font(SystemFont.Default, 12) };
    private readonly Label keyStatus = new() { Wrap = WrapMode.Word, TextAlignment = TextAlignment.Left };
    private readonly Button saveKey = KeyButton("KEY 저장");
    private readonly Button deleteKey = KeyButton("KEY 삭제");
    private readonly Button validateKey = KeyButton("KEY 검증");
    private CancellationTokenSource? viewLifetime;
    private bool keyBusy, keyKnown, keyStored, syncingKey;
    private int generation;
    private long observedKeyRevision = -1;

    public KeySection() : this(VWorldKey.Keys, (key, cancel) => SiteData.CheckKeyAsync(key, cancel)) { }

    internal KeySection(KeyAccess keys, Func<string, CancellationToken, Task<bool>> validate)
    {
        this.keys = keys;
        this.validate = validate;
        UiFix.AddLabelStyles(this);
        keyInput.Content = maskedKey;
        maskedKey.ToolTip = visibleKey.ToolTip = "KEY는 이 컴퓨터의 Rhino 설정에 저장합니다. 저장한 KEY를 바꾸려면 먼저 삭제하세요.";
        var actions = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 6, VerticalContentAlignment = VerticalAlignment.Center };
        foreach (var button in new[] { saveKey, deleteKey, validateKey }) actions.Items.Add(button);
        actions.Items.Add(new StackLayoutItem(null, true));
        actions.Items.Add(showKey);
        Content = new StackLayout
        {
            Spacing = 8,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                new Label { Text = "VWorld KEY", Style = UiFix.Strong, TextAlignment = TextAlignment.Left },
                keyInput, actions, keyStatus,
            },
        };
        maskedKey.TextChanged += (_, _) => KeyTextChanged(maskedKey.Text, visibleKey);
        visibleKey.TextChanged += (_, _) => KeyTextChanged(visibleKey.Text, maskedKey);
        showKey.CheckedChanged += (_, _) => keyInput.Content = showKey.Checked == true ? visibleKey : maskedKey;
        saveKey.Click += (_, _) => SaveKey();
        deleteKey.Click += (_, _) => DeleteKey();
        validateKey.Click += async (_, _) => await ValidateKeyAsync();
        ApplyKeyState();
    }

    private static Button KeyButton(string text) => new() { Text = text, MinimumSize = new Size(68, 0), Font = new Font(SystemFont.Default, 12) };

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (viewLifetime is not null) return;
        viewLifetime = new CancellationTokenSource();
        generation++;
        keys.Changed += OnKeyChanged;
        LoadKey();
    }

    protected override void OnLoadComplete(EventArgs e)
    {
        base.OnLoadComplete(e);
        UiFix.LeftAlignLabels(this);
    }

    // 화면에서 내려가면 칸을 비운다. 다시 올라오면 저장소에서 새로 읽는다.
    protected override void OnUnLoad(EventArgs e)
    {
        Leave();
        base.OnUnLoad(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Leave();
        base.Dispose(disposing);
    }

    private void Leave()
    {
        if (viewLifetime is null) return;
        generation++;
        keys.Changed -= OnKeyChanged;
        viewLifetime.Cancel();
        viewLifetime.Dispose();
        viewLifetime = null;
        keyBusy = keyKnown = keyStored = false;
        observedKeyRevision = -1;
        showKey.Checked = false;
        SetKeyText("");
        keyStatus.Text = "";
        ApplyKeyState();
    }

    private void LoadKey()
    {
        try
        {
            Show(keys.Read());
            keyStatus.Text = "";
        }
        catch (Exception) { keyStatus.Text = "KEY를 읽지 못했습니다. Rhino 설정을 확인한 뒤 다시 여세요."; }
        ApplyKeyState();
    }

    private void Show(string stored)
    {
        observedKeyRevision = keys.Revision;
        keyKnown = true;
        keyStored = stored.Length > 0;
        SetKeyText(stored);
    }

    private void SaveKey()
    {
        if (!keyKnown || keyStored || keyBusy) return;
        try
        {
            // 다른 창에서 먼저 넣었으면 말없이 덮어쓰지 않고 그것을 보인다.
            if (!keys.Contains()) keys.Save(maskedKey.Text);
            showKey.Checked = false;
            LoadKey();
        }
        catch (ArgumentException) { keyStatus.Text = "저장할 VWorld KEY를 입력하세요."; }
        catch (Exception) { keyStatus.Text = "KEY를 저장하지 못했습니다. Rhino 설정을 확인하세요."; }
        ApplyKeyState();
    }

    private void DeleteKey()
    {
        if (!keyKnown || !keyStored || keyBusy) return;
        try
        {
            keys.Delete();
            showKey.Checked = false;
            LoadKey();
        }
        catch (Exception) { keyStatus.Text = "KEY를 삭제하지 못했습니다. Rhino 설정을 확인하세요."; }
        ApplyKeyState();
    }

    private async Task ValidateKeyAsync()
    {
        if (!keyKnown || keyBusy || viewLifetime is null) return;
        int view = generation;
        var cancel = viewLifetime.Token;
        var candidate = maskedKey.Text.Trim();
        var stored = keyStored;
        long revision = keys.Revision;
        if (candidate.Length == 0) { keyStatus.Text = "검증할 KEY를 입력하세요."; return; }
        keyBusy = true;
        keyStatus.Text = "KEY 검증 중…";
        ApplyKeyState();
        bool success;
        try { success = await validate(candidate, cancel); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
        catch (Exception) { success = false; }
        if (view != generation) return;
        keyBusy = false;
        // 검증하는 사이에 키가 바뀌었으면 옛 답은 버린다.
        if (revision != keys.Revision) { LoadKey(); return; }
        // 저장하지 않은 키의 검증은 저장된 키의 상태를 바꾸지 않는다.
        if (stored) keys.ReportValidation(revision, success);
        keyStatus.Text = success ? "검증 성공 · VWorld 필지 조회에 사용할 수 있습니다." : "KEY 검증에 실패했습니다. 유효성·허용 서비스·연결을 확인하세요.";
        ApplyKeyState();
    }

    // 다른 창에서 키를 넣거나 지웠다. 검증 결과만 바뀐 때는 revision이 그대로다.
    private void OnKeyChanged() => Application.Instance.AsyncInvoke(() =>
    {
        if (viewLifetime is null || keyBusy || observedKeyRevision == keys.Revision) return;
        LoadKey();
    });

    private void SetKeyText(string value)
    {
        syncingKey = true;
        try { maskedKey.Text = visibleKey.Text = value; }
        finally { syncingKey = false; }
    }

    private void KeyTextChanged(string value, TextControl other)
    {
        if (syncingKey) return;
        syncingKey = true;
        try { other.Text = value; }
        finally { syncingKey = false; }
        ApplyKeyState();
    }

    private void ApplyKeyState()
    {
        var state = KeyControlState.From(keyKnown, keyStored, keyBusy, !string.IsNullOrWhiteSpace(maskedKey.Text));
        maskedKey.Enabled = visibleKey.Enabled = state.InputEnabled;
        maskedKey.ReadOnly = visibleKey.ReadOnly = state.InputReadOnly;
        saveKey.Enabled = state.CanSave;
        deleteKey.Enabled = state.CanDelete;
        validateKey.Enabled = state.CanValidate;
        showKey.Enabled = state.CanReveal;
    }
}
