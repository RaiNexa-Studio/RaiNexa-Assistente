using System.Drawing;
using RaiNexa.Core.Services;
using RaiNexa.Core.Settings;

namespace RaiNexa.Windows.UI;

/// <summary>The accounts, what is left of each plan, and which AI does what. Used by the setup window and the settings.</summary>
internal sealed class AccountsSection
{
    private readonly AppController _controller;
    private readonly Dictionary<string, (Label State, Label Limits, Button SignIn)> _rows = [];
    private readonly HashSet<string> _busy = [];
    private readonly Button _refresh;
    private readonly ComboBox _worker;
    private readonly ComboBox _workerModel;
    private readonly ComboBox _effort;
    private readonly ComboBox _helper;
    private readonly ComboBox _helperModel;

    public AccountsSection(TableLayoutPanel grid, AppController controller)
    {
        _controller = controller;
        var s = controller.Settings;
        FormLayout.Header(grid, "Suas contas");
        foreach (var provider in AiProviders.WithSignIn)
        {
            var state = new Label { AutoSize = true, Margin = new Padding(0, 8, 12, 0), Text = "Procurando…" };
            var signIn = new Button { AutoSize = true, Text = "Entrar", Enabled = false };
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            line.Controls.AddRange([signIn, state]);
            // The size is set with the text: measured by itself, the last words were cut.
            var limits = new Label { AutoSize = false, ForeColor = SystemColors.GrayText, Margin = new Padding(6, 2, 3, 6), Visible = false };
            var rows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            rows.Controls.AddRange([line, limits]);
            FormLayout.Row(grid, AiProviders.Name(provider), rows);
            signIn.Click += async (_, _) => await SignInAsync(provider).ConfigureAwait(true);
            _rows[provider] = (state, limits, signIn);
        }

        _refresh = new Button { AutoSize = true, Text = "Atualizar limites" };
        _refresh.Click += async (_, _) => await RefreshAsync(askLimits: true).ConfigureAwait(true);
        FormLayout.Row(grid, "", _refresh, "O login acontece no programa oficial de cada empresa e no seu navegador. Eu não vejo a sua senha.");

        FormLayout.Header(grid, "Quem faz o quê");
        var worker = s.AgentProvider.Length != 0 ? s.AgentProvider : s.AiProvider;
        _worker = FormLayout.Row(grid, "Quem faz o trabalho", FormLayout.Choice(Providers(), worker));
        _workerModel = FormLayout.Row(grid, "Modelo", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
        _effort = FormLayout.Row(grid, "Esforço", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList },
            "É quem olha a tela e clica, e quem mais gasta do limite. No Claude, um passo com Haiku custa bem menos que com Sonnet. Esforço baixo é mais rápido e gasta menos.");
        _helper = FormLayout.Row(grid, "Quem entende o que você fala", FormLayout.Choice(Providers(), s.AiProvider));
        _helperModel = FormLayout.Row(grid, "Modelo", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList },
            "Só separa os pedidos e ajeita textos. Gasta pouco; o Haiku dá conta.");
        FillModels(_workerModel, worker, s.AgentModel, forWork: true);
        FillEfforts(s.AgentEffort);
        FillModels(_helperModel, s.AiProvider, s.CliModel, forWork: false);
        _worker.SelectedIndexChanged += (_, _) =>
        {
            FillModels(_workerModel, Worker, "", forWork: true);
            FillEfforts(Effort);
        };
        _workerModel.SelectedIndexChanged += (_, _) => FillEfforts(Effort);
        _helper.SelectedIndexChanged += (_, _) => FillModels(_helperModel, FormLayout.Selected(_helper, AiProviders.Claude), "", forWork: false);

        void Heard(string provider)
        {
            if (!grid.IsHandleCreated || grid.IsDisposed) return;
            try { grid.BeginInvoke(() => Show(provider)); }
            catch (InvalidOperationException) { } // Closed at this very moment.
        }

        Accounts.Changed += Heard;
        grid.Disposed += (_, _) => Accounts.Changed -= Heard;
        grid.HandleCreated += async (_, _) => await RefreshAsync(askLimits: false).ConfigureAwait(true);
        foreach (var provider in _rows.Keys) Show(provider);
    }

    private string Worker => FormLayout.Selected(_worker, AiProviders.Claude);
    private string Effort => FormLayout.Selected(_effort, "");

    private static (string, string)[] Providers() =>
        [.. AiProviders.WithSignIn.Select(p => (p, AiProviders.Name(p) + " (minha assinatura)")), (AiProviders.Gemini, "Gemini (com chave)"), (AiProviders.Other, "Outra IA (endereço e chave)"), (AiProviders.Api, "Groq (com chave)")];

    /// <summary>Copies the choices into the settings being saved.</summary>
    public void Save(AppSettings s)
    {
        s.AgentProvider = Worker;
        s.AgentModel = FormLayout.Selected(_workerModel, "");
        s.AgentEffort = Effort;
        s.AiProvider = FormLayout.Selected(_helper, AiProviders.Claude);
        s.CliModel = FormLayout.Selected(_helperModel, "");
    }

    private static void Fill(ComboBox combo, IEnumerable<(string Value, string Title)> options, string selected)
    {
        var list = options.Select(o => new Option<string>(o.Value, o.Title)).ToList();
        // A model typed in an older version stays available.
        if (list.All(o => o.Value != selected)) list.Add(new Option<string>(selected, selected));
        combo.BeginUpdate();
        combo.Items.Clear();
        combo.Items.AddRange([.. list]);
        combo.SelectedItem = list.First(o => o.Value == selected);
        combo.EndUpdate();
    }

    private static void FillModels(ComboBox combo, string provider, string selected, bool forWork)
    {
        IEnumerable<(string, string)> models = provider switch
        {
            AiProviders.Claude => Accounts.Models(provider).Select(m => (m.Id, m.Title)).Prepend(("", forWork ? "Padrão (Sonnet mais novo)" : "Padrão (Haiku)")),
            AiProviders.Other => [("", "O que estiver em Outras IAs")],
            _ => Accounts.Models(provider).Select(m => (m.Id, m.Title)).Prepend(("", "Padrão")),
        };
        Fill(combo, models, selected);
    }

    private void FillEfforts(string selected)
    {
        var efforts = Accounts.Models(Worker).FirstOrDefault(m => m.Id == FormLayout.Selected(_workerModel, ""))?.Efforts ?? Accounts.UsualEfforts;
        if (selected.Length != 0 && !efforts.Contains(selected)) selected = "";
        Fill(_effort, efforts.Select(e => (e, e switch
        {
            "low" => "Baixo: rápido e econômico",
            "medium" => "Médio",
            "high" => "Alto",
            "xhigh" => "Muito alto",
            _ => "Máximo: lento e gasta muito",
        })).Prepend(("", "Padrão do modelo")), selected);
        _effort.Enabled = AiProviders.HasSignIn(Worker) && efforts.Count != 0;
    }

    private void Show(string provider)
    {
        if (!_rows.TryGetValue(provider, out var row)) return;
        var account = Accounts.Of(provider);
        row.State.Text = _busy.Contains(provider) ? "Termine na janela que abriu e no navegador…"
            : account.SignedIn ? "Conectado" + (account.Plan.Length != 0 ? ", plano " + account.Plan : "")
            : account.Installed ? "Instalado neste PC. Falta entrar na conta."
            : "Não instalado neste PC. Eu instalo o programa oficial e abro o login.";
        row.State.ForeColor = account.SignedIn ? Brand.Teal : SystemColors.ControlText;
        row.SignIn.Text = account.SignedIn ? "Trocar de conta" : account.Installed ? "Entrar" : "Instalar e entrar";
        row.SignIn.Enabled = !_busy.Contains(provider);
        row.Limits.Text = account.Limits.Count != 0
            ? string.Join(Environment.NewLine, account.Limits) + (account.LimitsAt is { } at ? $"{Environment.NewLine}Visto às {at:HH:mm}" : "")
            : provider == AiProviders.Grok ? "O Grok ainda não conta o limite pra outros programas."
            : "Limites: clique em Atualizar limites.";
        row.Limits.Size = new Size(row.Limits.Font.Height * 28, (row.Limits.Font.Height * row.Limits.Text.Split(Environment.NewLine).Length) + 6);
        row.Limits.Visible = account.SignedIn;
        // The list of models comes from the account.
        if (Worker == provider) FillModels(_workerModel, provider, FormLayout.Selected(_workerModel, ""), forWork: true);
        if (FormLayout.Selected(_helper, "") == provider) FillModels(_helperModel, provider, FormLayout.Selected(_helperModel, ""), forWork: false);
    }

    private async Task RefreshAsync(bool askLimits)
    {
        _refresh.Enabled = false;
        _refresh.Text = "Vendo…";
        try { await Task.WhenAll(_rows.Keys.Select(p => Task.Run(() => Accounts.RefreshAsync(p, askLimits, CancellationToken.None)))).ConfigureAwait(true); }
        finally
        {
            if (!_refresh.IsDisposed)
            {
                _refresh.Enabled = true;
                _refresh.Text = "Atualizar limites";
            }
        }
    }

    private async Task SignInAsync(string provider)
    {
        _busy.Add(provider);
        Show(provider);
        try
        {
            await Accounts.SignInAsync(provider, CancellationToken.None).ConfigureAwait(true);
            _controller.AccountChanged();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show("Não consegui abrir o login: " + ex.Message, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy.Remove(provider);
            if (!_refresh.IsDisposed) Show(provider);
        }
    }
}
