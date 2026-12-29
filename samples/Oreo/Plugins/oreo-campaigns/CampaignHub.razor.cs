using System.Text.Json;
using BlazorCncnetClient.Infrastructure.Theme;
using CnCNetClient.Core;
using InfiniFrame;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace Oreo.Campaigns;

public partial class CampaignHub : IDisposable
{
    [Inject] private CampaignLibrary Library { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;
    [Inject] private IJSRuntime Js { get; set; } = null!;
    [Inject] private IInfiniFrameWindow Window { get; set; } = null!;
    [Inject] private IThemeProvider Theme { get; set; } = null!;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationToken Token => lifetime.Token;
    private bool disposed;
    private bool visible;
    private bool needModal;
    private bool busy;
    private bool inGame;
    private bool playingElsewhere;
    private string? message;
    private string? error;
    private string? art;
    private string? confirmation;
    private int fileKey;
    private Book? current;
    private PendingBook? pending;
    private OpenReply? details;
    private State? Progress => details?.State;
    private string panel = "missions";
    private string? selectedStage;
    private Mission? Mission => Progress?.Stages.FirstOrDefault(t => t.Id == selectedStage) ?? Progress?.Selected;
    private bool Locked => busy || inGame || playingElsewhere || pending is not null || confirmation is not null;
    private static string Number(int value) => value.ToString("00");
    private static int SlotIndex(string slot) => slot switch { "second" => 2, "third" => 3, _ => 1 };
    private static string Outcome(string value) => value switch
    {
        "won" => "行动成功", "lost" => "行动失败", "draw" => "平局", "quit" => "已中止",
        "interrupted" => "行动中断", "failed" => "运行异常", _ => "行动记录"
    };
    private static string Display(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => "是", JsonValueKind.False => "否", _ => v.ToString()
    };
    private static string Relation(string op) => op switch
    {
        "lt" => "＜", "gt" => "＞", "ge" => "≥", "le" => "≤", "ne" => "≠", _ => "="
    };
    private static string ThemeClass(string id) => id switch
    {
        "polar-echo-chronicle" => "polar", "nightwatch" => "power", "signal" => "signal", _ => "other"
    };

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && Library.Enabled && !Library.Classic)
        {
            await Show();
            return;
        }
        if (needModal && visible && !disposed)
        {
            needModal = false;
            try { await Js.InvokeVoidAsync("oreoCampaigns.open", "oreo-campaigns"); }
            catch (JSException)
            {
                // The classic page stays reachable if client assets failed to load.
                visible = false;
                error = "战役界面资源未加载，请刷新或修复插件。";
                StateHasChanged();
            }
        }
    }

    private async Task Work(Func<Task> action)
    {
        if (busy || disposed) return;
        busy = true;
        message = error = null;
        StateHasChanged();
        try { await action(); }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            busy = false;
            if (!disposed) StateHasChanged();
        }
    }

    private Task Show()
    {
        Library.Classic = false;
        visible = needModal = true;
        return Work(() => Scan(null));
    }

    private async Task Scan(string? file)
    {
        await Library.Refresh(Token);
        string? preferred = file ?? current?.File ?? Library.Preferred();
        var book = Library.Books.FirstOrDefault(b => b.File == preferred) ?? Library.Books.FirstOrDefault();
        current = null;
        details = null;
        selectedStage = art = null;
        panel = "missions";
        if (book is not null) await Choose(book);
    }

    private async Task Choose(Book book)
    {
        current = book;
        details = null;
        selectedStage = art = null;
        panel = "missions";
        Assign(await Library.Open(book, null, Token));
        StateHasChanged();
        try { art = await Library.Artwork(book, Token); }
        catch (Exception ex) when (ex is not OperationCanceledException) { message = "封面不可用 · " + ex.Message; }
        if (Progress?.Running == true) _ = Follow(book, Progress.Slot);
    }

    private void Assign(OpenReply reply)
    {
        details = reply;
        selectedStage = reply.State?.Stage;
    }

    private async Task Follow(Book book, string slot)
    {
        if (playingElsewhere) return;
        playingElsewhere = true;
        try
        {
            while (!disposed && current == book && Progress?.Running == true)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), Token);
                if (disposed || current != book) return;
                Assign(await Library.Open(book, slot, Token));
            }
        }
        catch (OperationCanceledException) when (disposed) { }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            playingElsewhere = false;
            if (!disposed) StateHasChanged();
        }
    }

    private async Task Classic()
    {
        if (inGame || busy) return;
        CancelPrompt();
        Library.Classic = true;
        try { await Js.InvokeVoidAsync("oreoCampaigns.close", "oreo-campaigns"); }
        catch (JSException) { }
        visible = false;
    }

    private async Task Back()
    {
        await Classic();
        Library.Classic = false;
        Nav.NavigateTo("/menu");
    }

    private void Tab(string name)
    {
        panel = name;
        error = message = null;
    }

    private Task SelectSlot(string slot) => Work(async () =>
    {
        Assign(await Library.Open(current!, slot, Token));
        panel = "missions";
        if (Progress?.Running == true) _ = Follow(current!, slot);
    });

    private Task SelectStage(Mission stage)
    {
        if (!stage.Unlocked || stage.Id == Progress?.Stage)
        {
            selectedStage = stage.Id;
            return Task.CompletedTask;
        }
        return Change("select", stage.Id);
    }

    private Task Change(string action, string? id = null) => Work(async () =>
    {
        confirmation = null;
        Assign(await Library.Change(current!, Progress!, action, id, Token));
        message = action switch
        {
            "archive" => "旧进度已备份，可以从进度管理中恢复。",
            "restore" => "已恢复上次重开的进度。",
            "buy" => "补给已兑换。", "equip" => "已装备。", "unequip" => "已卸下。", _ => null
        };
        if (action is "next" or "restore" or "archive") panel = "missions";
    });

    private Task Launch() => Work(async () =>
    {
        if (current is null || Progress is not { CanPlay: true } state || Library.Playing) return;
        Book book = current;
        bool minimized = false;
        inGame = true;
        bool started = false;
        try
        {
            try { await Js.InvokeVoidAsync("cncnet.stopMenuMusic", 150); } catch (JSException) { }
            StateHasChanged();
            var result = await Library.Play(book, state, () =>
            {
                started = true;
                if (!disposed && UserINISettings.Instance.MinimizeWindowsOnGameStart.Value)
                {
                    try { Window.Features.State.SetMinimized(true); minimized = true; }
                    catch (Exception) { /* Optional window integration must not lose settlement. */ }
                }
                return Task.CompletedTask;
            });
            if (disposed) return;
            panel = "missions";
            if (result.Last is { Outcome: "failed" } failed)
                error = PlayerChannel.Explain(failed.Reason);
            else if (!started) error = "未能进入战场。请检查游戏资源目录。";
        }
        finally
        {
            inGame = false;
            if (minimized)
            {
                try { Window.Features.State.SetMinimized(false); } catch (Exception) { }
            }
            if (!disposed)
            {
                try
                {
                    var ini = UserINISettings.Instance;
                    if (ini.PlayMainMenuMusic.Value && Theme.Current.MusicUrl is { Length: > 0 } url)
                        await Js.InvokeVoidAsync("cncnet.playMenuMusic", url, Math.Clamp(ini.SoundVolume.Value * ini.ScoreVolume.Value, 0, 1));
                }
                catch (JSException) { }
                Assign(await Library.Open(book, state.Slot, Token));
                if (Progress?.Running == true) _ = Follow(book, state.Slot);
            }
        }
    });

    private Task Import(InputFileChangeEventArgs args) => Work(async () =>
    {
        try
        {
            if (args.FileCount != 1) throw new IOException("请一次导入一个战役包。");
            pending = await Library.Stage(args.File, Token);
            if (pending.Replaces is null) await Commit();
        }
        finally { fileKey++; }
    });

    private async Task Commit()
    {
        if (pending is null) return;
        var next = pending;
        pending = null;
        string file;
        try { file = await Library.Install(next, Token); }
        finally { Library.Discard(next); }
        await Scan(file);
        message = $"《{next.Info.Title}》已安装。";
    }

    private void CancelPrompt()
    {
        if (pending is not null) Library.Discard(pending);
        pending = null;
        confirmation = null;
    }

    public void Dispose()
    {
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        CancelPrompt();
    }
}
