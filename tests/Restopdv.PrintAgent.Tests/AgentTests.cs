using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Restopdv.PrintAgent.Core.Interfaces;
using Restopdv.PrintAgent.Core.Models;
using Restopdv.PrintAgent.Infrastructure.Configuration;
using Restopdv.PrintAgent.Infrastructure.Printing;
using Restopdv.PrintAgent.Infrastructure.Startup;
using Restopdv.PrintAgent.UI;
using Restopdv.PrintAgent.App;

internal static class AgentTests
{
    private static int _passed, _failed;
    private static readonly List<object> Outcomes = new();
    private static readonly string Results = Path.Combine(Environment.CurrentDirectory, "scratch", "evidencias", "print-agent-20261120", Guid.NewGuid().ToString("N"));
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static T Control<T>(SettingsForm form, string name) where T : Control => Program.Descendants(form).OfType<T>().Single(c => c.Name == name);
    private static async Task Until(Func<bool> condition, int timeout = 5000)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition()) { if (elapsed.ElapsedMilliseconds > timeout) throw new TimeoutException("Condição de UI não concluída."); await Task.Delay(15); }
    }
    private static async Task Case(string name, Func<Task> action)
    {
        try { await action(); _passed++; Outcomes.Add(new { Cenario = name, Aprovado = true }); Console.WriteLine($"APROVADO: {name}"); }
        catch (Exception ex) { _failed++; Outcomes.Add(new { Cenario = name, Aprovado = false, Erro = ex.ToString() }); Console.WriteLine($"FALHOU: {name}\n{ex}"); }
    }
    private static IReadOnlyList<PrinterInfo> Four() => new[]
    {
        new PrinterInfo { Name = "Caixa", DisplayName = "Caixa", IsValid = true, DriverName = "Driver gráfico" },
        new PrinterInfo { Name = "Cozinha", DisplayName = "Cozinha", IsValid = true, DriverName = "Driver gráfico" },
        new PrinterInfo { Name = "Arquivo", DisplayName = "Arquivo", IsValid = true, IsVirtual = true, DriverName = "Microsoft Print To PDF" },
        new PrinterInfo { Name = "Desconectada", DisplayName = "Desconectada", IsValid = false }
    };
    private static AgentSettings Existing() => new()
    {
        AutoStart = true, SelectedPrinterId = "principal", LastTestPrinter = "Caixa", LastTestPrint = new DateTime(2026, 11, 19, 21, 52, 0),
        Printers = new() { new() { Id = "principal", Name = "Cozinha", DisplayName = "Cozinha" } }
    };
    private sealed class Fixture : IDisposable
    {
        internal readonly MemoryConfiguration Configuration;
        internal readonly FakeDiscovery Discovery;
        internal readonly FakeAutoStart Startup = new();
        internal readonly FakeTransport Transport = new();
        internal readonly MemoryLog Log = new();
        internal readonly SettingsForm Form;
        internal Fixture(AgentSettings? settings = null, IReadOnlyList<PrinterInfo>? printers = null, int delay = 0, Exception? failure = null)
        {
            Configuration = new() { Settings = settings ?? new() };
            Discovery = new() { Printers = printers ?? Four(), DelayMs = delay, Failure = failure };
            Form = new(Configuration, Discovery, Transport, Startup, Log);
            Form.ConfirmRemoval = _ => true;
        }
        internal async Task Show()
        {
            Form.Show();
            await Until(() => Configuration.Loads > 0 && !Control<Label>(Form, "discoveryStatus").Text.StartsWith("Buscando") && Control<Button>(Form, "refreshPrinters").Enabled);
        }
        internal void Select(string list, int index)
        {
            var control = Control<ListView>(Form, list); control.Items[index].Selected = true; control.Select();
        }
        internal void Click(string button) => Control<Button>(Form, button).PerformClick();
        public void Dispose() => Form.Dispose();
    }

    internal static async Task<int> Run()
    {
        Directory.CreateDirectory(Results);
        await Case("descoberta: zero impressoras", () =>
        {
            var service = new WindowsPrinterDiscovery(new FakeCatalog { NamesList = Array.Empty<string>() }, new MemoryLog());
            Check(service.GetInstalledPrinters().Count == 0, "Lista vazia incorreta."); return Task.CompletedTask;
        });
        await Case("descoberta: quatro filas, incluindo desconectada e erro por item", () =>
        {
            var logs = new MemoryLog(); var catalog = new FakeCatalog { ThrowRead = "Desconectada" };
            var result = new WindowsPrinterDiscovery(catalog, logs).GetInstalledPrinters();
            Check(result.Count == 4 && !result.Single(p => p.Name == "Desconectada").IsValid, "Fila com erro foi ocultada.");
            Check(logs.Entries.Any(e => e.Exception != null), "Erro por item não foi registrado."); return Task.CompletedTask;
        });
        await Case("descoberta: falha global não é lista vazia silenciosa", () =>
        {
            var log = new MemoryLog(); var discovery = new WindowsPrinterDiscovery(new FakeCatalog { FailEnumeration = true }, log);
            try { discovery.GetInstalledPrinters(); throw new Exception("Deveria falhar."); } catch (InvalidOperationException) { }
            Check(log.Entries.Any(e => e.Level == LogLevel.Error && e.Exception != null), "Erro sem stack trace."); return Task.CompletedTask;
        });
        await Case("construtor não consulta disco, impressoras ou auto-start", () =>
        {
            using var f = new Fixture(Existing());
            Check(f.Configuration.Loads == 0 && f.Discovery.Calls == 0 && f.Startup.Writes == 0, "Há I/O no construtor."); return Task.CompletedTask;
        });
        await Case("bandeja recebe atualizações de background na UI Thread", async () =>
        {
            var thread = Environment.CurrentManagedThreadId; var done = new TaskCompletionSource<int>();
            using var ui = new TrayUiCoordinator();
            await Task.Run(() => ui.Post(() => done.SetResult(Environment.CurrentManagedThreadId)));
            Check(await done.Task.WaitAsync(TimeSpan.FromSeconds(3)) == thread, "Atualização não retornou à UI Thread.");
            ui.Dispose(); await Task.Run(() => ui.Post(() => throw new Exception("Callback tardio")));
        });
        await Case("carregar checkbox da bandeja não grava auto-start sem clique", () =>
        {
            var writes = 0; using var ui = new TrayUiCoordinator(); using var item = new ToolStripMenuItem();
            ui.BindAutoStart(item, _ => writes++); ui.SetAutoStart(item, true); Check(writes == 0, "Carga inicial disparou gravação.");
            item.Checked = false; Check(writes == 1, "Mudança explícita do operador ignorada."); return Task.CompletedTask;
        });
        await Case("virtual e offline são derivados do spooler, não do nome editável", () =>
        {
            var info = new PrinterInfo { Name = "Impressora personalizada", IsValid = true };
            WindowsPrinterCatalog.ApplyNative(info, "Microsoft Print To PDF", "PORTPROMPT:", 0, 0);
            Check(info.IsVirtual && info.IsValid, "Driver virtual não reconhecido.");
            WindowsPrinterCatalog.ApplyNative(info, "Driver gráfico", "USB002", 0x80, 0);
            Check(!info.IsValid && !info.IsVirtual, "Estado offline explícito ignorado.");
            return Task.CompletedTask;
        });
        await Case("listas exibem quatro disponíveis e configurações existentes na UI Thread", async () =>
        {
            using var f = new Fixture(Existing()); await f.Show();
            Check(Control<ListView>(f.Form, "availablePrinters").Items.Count == 4, "Disponíveis ausentes.");
            Check(Control<ListView>(f.Form, "configuredPrinters").Items.Count == 1, "Configuradas ausentes.");
            Check(f.Startup.Writes == 0 && f.Configuration.Saves == 0, "Carga inicial modificou configuração/auto-start.");
            Check(!f.Log.Entries.Any(e => e.Level >= LogLevel.Error), "Erro na UI.");
        });
        await Case("zero impressoras e configurações vazias: ações desabilitadas", async () =>
        {
            using var f = new Fixture(printers: Array.Empty<PrinterInfo>()); await f.Show();
            Check(Control<Label>(f.Form, "discoveryStatus").Text.Contains("Nenhuma"), "Estado vazio não exibido.");
            Check(!Control<Button>(f.Form, "addPrinter").Enabled && !Control<Button>(f.Form, "testPrint").Enabled, "Ações sem seleção habilitadas.");
        });
        await Case("configuração ilegível desabilita alterações e não salva defaults", async () =>
        {
            using var f = new Fixture(Existing()); f.Configuration.LoadFailure = new IOException("JSON indisponível"); await f.Show();
            Check(!Control<Button>(f.Form, "addPrinter").Enabled && !Control<CheckBox>(f.Form, "autoStart").Enabled && f.Configuration.Saves == 0 && f.Startup.Writes == 0, "Falha de carga permitiu escrita.");
        });
        await Case("falha de descoberta preserva lista salva e permite atualizar", async () =>
        {
            using var f = new Fixture(Existing(), failure: new IOException("Falha Windows do ensaio")); await f.Show();
            Check(Control<ListView>(f.Form, "configuredPrinters").Items.Count == 1, "Configuração desapareceu.");
            Check(Control<Label>(f.Form, "discoveryStatus").Text.Contains("Erro"), "Erro não exibido.");
            Check(f.Log.Entries.Any(e => e.Exception?.Contains("IOException") == true), "Exceção não registrada.");
            f.Discovery.Failure = null; f.Click("refreshPrinters"); await Until(() => Control<ListView>(f.Form, "availablePrinters").Items.Count == 4);
        });
        await Case("adicionar, persistir e impedir duplicidade sem trocar principal", async () =>
        {
            using var f = new Fixture(Existing()); await f.Show(); f.Select("availablePrinters", 0); f.Click("addPrinter");
            await Until(() => f.Configuration.Saves == 1 && Control<Button>(f.Form, "refreshPrinters").Enabled);
            Check(f.Configuration.Settings.Printers.Count == 2 && f.Configuration.Settings.SelectedPrinterId == "principal", "Adicionar trocou principal.");
            f.Select("availablePrinters", 0); Check(!Control<Button>(f.Form, "addPrinter").Enabled, "Duplicidade permitida.");
        });
        await Case("definir principal explícita e remover sem fallback automático", async () =>
        {
            var settings = Existing(); settings.Printers.Add(new() { Id = "segunda", Name = "Caixa", DisplayName = "Caixa" });
            using var f = new Fixture(settings); await f.Show(); f.Select("configuredPrinters", 1); f.Click("setPrimary");
            await Until(() => f.Configuration.Settings.SelectedPrinterId == "segunda");
            await Until(() => Control<Button>(f.Form, "refreshPrinters").Enabled); f.Select("configuredPrinters", 1); f.Click("removePrinter");
            await Until(() => f.Configuration.Settings.Printers.Count == 1);
            Check(f.Configuration.Settings.SelectedPrinterId == "", "Remoção escolheu outra impressora automaticamente.");
        });
        await Case("falha de persistência mantém estado e lista anteriores", async () =>
        {
            using var f = new Fixture(Existing()); await f.Show(); f.Configuration.FailSave = true; f.Select("availablePrinters", 0); f.Click("addPrinter");
            await Until(() => Control<Label>(f.Form, "feedback").Text.Contains("Não foi possível salvar"));
            Check(f.Configuration.Settings.Printers.Count == 1 && Control<ListView>(f.Form, "configuredPrinters").Items.Count == 1, "Falha deixou estado parcial.");
        });
        await Case("falha ao salvar auto-start recupera preferência anterior sem recursão", async () =>
        {
            using var f = new Fixture(Existing()); await f.Show(); f.Configuration.FailSave = true; f.Startup.Enabled = true;
            Control<CheckBox>(f.Form, "autoStart").Checked = false;
            await Until(() => f.Startup.Writes >= 2 && Control<CheckBox>(f.Form, "autoStart").Checked);
            Check(f.Startup.Enabled && f.Configuration.Settings.AutoStart && f.Startup.Writes == 2, "Auto-start ficou divergente ou entrou em recursão.");
        });
        await Case("principal e histórico têm identidades distintas", async () =>
        {
            using var f = new Fixture(Existing()); await f.Show();
            Check(Control<Label>(f.Form, "agentStatus").Text.Contains("Cozinha"), "Principal errada.");
            Check(Control<Label>(f.Form, "lastPrintStatus").Text.Contains("Caixa"), "Histórico usado como principal.");
        });
        await Case("desconectadas e virtuais aparecem sem teste térmico ou fallback", async () =>
        {
            var settings = Existing(); settings.Printers.Add(new() { Name = "Desconectada" }); settings.Printers.Add(new() { Name = "Arquivo" });
            using var f = new Fixture(settings); await f.Show(); f.Select("configuredPrinters", 1);
            Check(!Control<Button>(f.Form, "testPrint").Enabled, "Desconectada pode imprimir."); f.Select("configuredPrinters", 2);
            Check(!Control<Button>(f.Form, "testPrint").Enabled && Control<Label>(f.Form, "selectionStatus").Text.Contains("virtual"), "Virtual não identificada.");
        });
        await Case("duplo clique não duplica teste e destino é o selecionado", async () =>
        {
            var settings = Existing(); settings.Printers.Add(new() { Name = "Caixa" }); using var f = new Fixture(settings); await f.Show();
            f.Transport.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously); f.Select("configuredPrinters", 1); f.Click("testPrint"); f.Click("testPrint");
            Check(f.Transport.Requests.SequenceEqual(new[] { "Caixa" }), "Destino incorreto ou envio duplicado.");
            f.Transport.Pending.SetResult(PrintResult.Ok("SIMULADO", 0)); await Until(() => f.Configuration.Settings.LastTestPrinter == "Caixa");
            Check(f.Configuration.Settings.SelectedPrinterId == "principal", "Teste trocou principal.");
        });
        await Case("falha assíncrona de impressão registra erro sem retry", async () =>
        {
            using var f = new Fixture(Existing()); await f.Show(); f.Transport.Fail = true; f.Select("configuredPrinters", 0); f.Click("testPrint");
            await Until(() => Control<Label>(f.Form, "feedback").Text.Contains("não confirmado"));
            Check(f.Transport.Requests.Count == 1 && f.Log.Entries.Any(e => e.Exception != null), "Falha sem registro ou com retry.");
        });
        await Case("carga lenta mantém UI responsiva e indica busca", async () =>
        {
            using var f = new Fixture(delay: 400); f.Configuration.DelayMs = 150; var ticks = 0;
            using var timer = new System.Windows.Forms.Timer { Interval = 20 }; timer.Tick += (_, _) => ticks++; timer.Start(); f.Form.Show();
            Check(Control<Label>(f.Form, "discoveryStatus").Text.Contains("Buscando"), "Sem estado de busca.");
            await Until(() => f.Discovery.Calls > 0 && !Control<Label>(f.Form, "discoveryStatus").Text.StartsWith("Buscando") && Control<Button>(f.Form, "refreshPrinters").Enabled);
            Check(ticks >= 3 && f.Discovery.ThreadId != Environment.CurrentManagedThreadId, "Consulta bloqueou a UI.");
        });
        await Case("fechar durante descoberta cancela aplicação tardia e reabertura funciona", async () =>
        {
            using var f = new Fixture(Existing(), delay: 300); f.Form.Show(); await Until(() => f.Discovery.Calls > 0); f.Form.Close();
            await Task.Delay(400); Check(!f.Form.Visible && Control<ListView>(f.Form, "availablePrinters").Items.Count == 0, "Resultado aplicado após ocultação.");
            f.Discovery.DelayMs = 0; await f.Show(); Check(Control<ListView>(f.Form, "availablePrinters").Items.Count == 4, "Reabertura não recarregou.");
        });
        await Case("JSON: persistência preserva campos, principal e histórico", () =>
        {
            var path = Path.Combine(Results, "settings.json"); var service = new JsonConfigurationService(path); var before = Existing();
            service.Save(before); var after = service.Load(); Check(after.Printers.Count == 1 && after.SelectedPrinterId == before.SelectedPrinterId && after.LastTestPrinter == before.LastTestPrinter && after.AutoStart, "Round trip alterou dados.");
            return Task.CompletedTask;
        });
        await Case("JSON inválido não é convertido em configuração vazia nem sobrescrito", () =>
        {
            var path = Path.Combine(Results, "corrompido.json"); File.WriteAllText(path, "{invalido");
            try { new JsonConfigurationService(path).Load(); throw new Exception("Deveria falhar."); } catch (InvalidOperationException) { }
            Check(File.ReadAllText(path) == "{invalido", "Arquivo foi modificado."); return Task.CompletedTask;
        });
        await Case("campos JSON adicionais existentes são preservados sem migração", () =>
        {
            var path = Path.Combine(Results, "extras.json");
            File.WriteAllText(path, "{\"printers\":[{\"id\":\"p\",\"name\":\"Caixa\",\"larguraLegada\":80}],\"opcaoLegada\":true}");
            var service = new JsonConfigurationService(path); var settings = service.Load(); service.Save(settings);
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            Check(json.RootElement.GetProperty("opcaoLegada").GetBoolean() && json.RootElement.GetProperty("printers")[0].GetProperty("larguraLegada").GetInt32() == 80, "Campos legados foram perdidos.");
            return Task.CompletedTask;
        });
        await ConnectionTests.Run(Case);
        await Case("POS-80 integrada: recebe raster pela rede e renderiza os pixels enviados", async () =>
        {
            using var capture = new Pos80Capture(0);
            var received = new TaskCompletionSource<(int, Bitmap?)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var running = capture.ReceiveAsync((size, bitmap) =>
            {
                received.SetResult((size, bitmap));
                return Task.CompletedTask;
            }, () => received.TrySetException(new IOException("Recepção interrompida.")));
            using var socket = new System.Net.Sockets.TcpClient();
            await socket.ConnectAsync(System.Net.IPAddress.Loopback, capture.BoundPort);
            byte[] bytes = [0x1b, 0x40, 0x1d, 0x76, 0x30, 0, 1, 0, 2, 0, 0x80, 0x01];
            await socket.GetStream().WriteAsync(bytes);
            socket.Client.Shutdown(System.Net.Sockets.SocketShutdown.Send);
            var (size, image) = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using (image)
            {
                Check(size == bytes.Length && image is { Width: 8, Height: 2 }, "Dimensões ou volume da captura incorretos.");
                Check(image!.GetPixel(0, 0).R == 0 && image.GetPixel(7, 1).R == 0 && image.GetPixel(3, 0).R == 255,
                    "O bitmap não corresponde aos bytes recebidos.");
            }
        });
        await Case("atualizações: somente versão estável mais recente e pacote com digest", () =>
        {
            using var published = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                tag_name = "v1.2.0",
                draft = false,
                prerelease = false,
                assets = new[] { new { name = AgentUpdates.AssetName, id = 42, size = 512, digest = "sha256:" + new string('a', 64) } }
            }));
            Check(AgentUpdates.ReadRelease(published.RootElement, "1.2.0-rc.2")?.AssetId == 42, "Não encontrou a versão estável.");
            Check(AgentUpdates.ReadRelease(published.RootElement, "1.2.0") == null, "Tentaria reinstalar a mesma versão.");
            Check(AgentUpdates.ReadRelease(published.RootElement, "1.3.0") == null, "Permitiria downgrade.");
            Check(UpdateForm.IsDowngrade("1.2.0", "1.2.0-rc.2"), "Pacote manual rebaixaria uma versão estável.");
            Check(UpdateForm.IsDowngrade("1.2.0-rc.2", "1.2.0-rc.1"), "Pacote manual rebaixaria a versão candidata.");
            Check(AgentUpdates.IsInstaller("Restopdv.PrintAgent-win-x64 (1).exe") &&
                !AgentUpdates.IsInstaller("Restopdv.PrintAgent.exe"), "O atalho instalado voltaria a executar o instalador.");
            using var invalid = JsonDocument.Parse(published.RootElement.GetRawText().Replace(new string('a', 64), "inválido"));
            try { AgentUpdates.ReadRelease(invalid.RootElement, "1.1.0"); }
            catch (InvalidDataException) { return Task.CompletedTask; }
            throw new Exception("Aceitou release sem digest verificável.");
        });
        await Case("atualizações: progresso visível e ação liberada após confirmação", () =>
        {
            using var dialog = new UpdateForm("Atualizar Print Agent");
            dialog.Stage("Baixando a atualização… 42%", 42);
            dialog.Show();
            var bar = Program.Descendants(dialog).OfType<ProgressBar>().Single();
            var button = Program.Descendants(dialog).OfType<Button>().Single();
            Check(bar.Visible && bar.Value == 42 && !button.Enabled, "O download não exibiu o progresso.");
            dialog.Finish("Atualização concluída.", true);
            Check(bar.Value == 100 && button.Visible && button.Enabled && button.Text == "Concluir", "A confirmação de sucesso ficou indisponível.");
            return Task.CompletedTask;
        });
        await Case("atualizações: valida hash e versão, troca binário e preserva cópia anterior", async () =>
        {
            var folder = Path.Combine(Results, "atualizacao");
            Directory.CreateDirectory(folder);
            var source = typeof(AgentUpdates).Assembly.Location;
            var destination = Path.Combine(folder, "agente.exe");
            var bytes = await File.ReadAllBytesAsync(source);
            var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            var release = new AgentRelease(AgentUpdates.CurrentVersion, 42, bytes.Length, digest);
            await AgentUpdates.VerifyAsync(source, release);
            File.WriteAllText(destination, "versão anterior");
            UpdateForm.InstallFile(source, destination);
            Check(File.ReadAllText(destination + ".previous") == "versão anterior", "Perdeu o binário anterior.");
            UpdateForm.InstallFile(source, destination);
            await AgentUpdates.VerifyAsync(destination, release);
            try { await AgentUpdates.VerifyAsync(destination, release with { Sha256 = new string('0', 64) }); }
            catch (InvalidDataException) { return; }
            throw new Exception("Aceitou arquivo com hash divergente.");
        });
        foreach (var diagnosticScale in new[] { 1f, 1.25f, 1.5f })
        {
            await Case($"diagnóstico: seis ações visíveis na janela compacta a {diagnosticScale:P0}", async () =>
            {
                using var fixture = new Fixture(Existing());
                using var dialog = new DiagnosticsForm(fixture.Configuration, fixture.Discovery, fixture.Transport, fixture.Startup, fixture.Log);
                dialog.Scale(new SizeF(diagnosticScale, diagnosticScale));
                dialog.Size = new Size((int)(450 * diagnosticScale), (int)(400 * diagnosticScale));
                dialog.Show();
                await Task.Delay(30);
                var bounds = dialog.RectangleToScreen(dialog.ClientRectangle);
                var buttons = Program.Descendants(dialog).OfType<Button>().ToArray();
                Check(buttons.Length == 6 && buttons.All(b => b.Visible && bounds.Contains(b.RectangleToScreen(b.ClientRectangle))),
                    $"Janela {bounds}. Ações: {string.Join(", ", buttons.Select(b => $"{b.Name} {b.Visible} {b.RectangleToScreen(b.ClientRectangle)}"))}");
                Check(buttons.Single(b => b.Name == "printPreview").TabStop && dialog.CancelButton != null, "Prévia e Fechar precisam de acesso por teclado.");
            });
        }
        await LocalBrowserTests.Run(Case);
        foreach (var scale in new[] { 1f, 1.25f, 1.5f })
        {
            await Case($"layout: escala simulada {scale:P0}, listas legíveis e controles sem sobreposição", async () =>
            {
                using var f = new Fixture(Existing()); await f.Show();
                f.Form.Scale(new SizeF(scale, scale)); f.Form.Size = new Size((int)(900 * scale), (int)(700 * scale)); f.Form.PerformLayout();
                await Task.Delay(80);
                foreach (var list in Program.Descendants(f.Form).OfType<ListView>())
                {
                    Check(list.ClientSize.Height >= 100, "Altura útil da lista insuficiente.");
                    Check(list.Columns.Cast<ColumnHeader>().Sum(c => c.Width) <= list.ClientSize.Width, "Colunas excedem a largura.");
                }
                foreach (var panel in Program.Descendants(f.Form).OfType<TableLayoutPanel>())
                {
                    var positions = panel.Controls.Cast<Control>().Select(c => panel.GetPositionFromControl(c)).ToArray();
                    Check(positions.Distinct().Count() == positions.Length, "Dois controles na mesma célula.");
                    var children = panel.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
                    for (int a = 0; a < children.Length; a++) for (int b = a + 1; b < children.Length; b++)
                        Check(!children[a].Bounds.IntersectsWith(children[b].Bounds), "Controles sobrepostos no layout.");
                }
                using var image = new Bitmap(f.Form.Width, f.Form.Height); f.Form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(Results, $"layout-{(int)(scale * 100)}.png"));
            });
        }
        File.WriteAllText(Path.Combine(Results, "resultados.json"), JsonSerializer.Serialize(new { Aprovados = _passed, Falhas = _failed, Cenarios = Outcomes }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"RESULTADO: {_passed} aprovados; {_failed} falhas. Evidências: {Results}");
        return _failed == 0 ? 0 : 1;
    }
}

internal sealed class FakeDiscovery : IPrinterDiscovery
{
    internal IReadOnlyList<PrinterInfo> Printers = Array.Empty<PrinterInfo>();
    internal int Calls, DelayMs, ThreadId;
    internal Exception? Failure;
    public IReadOnlyList<PrinterInfo> GetInstalledPrinters() { Calls++; ThreadId = Environment.CurrentManagedThreadId; if (DelayMs > 0) Thread.Sleep(DelayMs); if (Failure != null) throw Failure; return Printers; }
    public PrinterInfo? GetDefaultPrinter() => Printers.FirstOrDefault();
    public PrinterInfo? RefreshPrinter(string name) => Printers.FirstOrDefault(p => p.Name == name);
}
internal sealed class FakeCatalog : IWindowsPrinterCatalog
{
    internal IReadOnlyList<string> NamesList = new[] { "Caixa", "Cozinha", "Arquivo", "Desconectada" };
    internal bool FailEnumeration;
    internal string? ThrowRead;
    public IReadOnlyList<string> Names() => FailEnumeration ? throw new IOException("Erro de enumeração do ensaio") : NamesList;
    public string DefaultName() => "Caixa";
    public PrinterInfo Read(string name) => name == ThrowRead ? throw new IOException("Erro nos metadados do ensaio") : new() { Name = name, DisplayName = name, IsValid = name != "Desconectada" };
}
