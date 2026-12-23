using MeuClima.Core.Sensors;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace MeuClima.Host;

/// <summary>Escuta os anúncios Bluetooth do termômetro da mesa, sem parear nem conectar.</summary>
/// <remarks>
/// Varredura passiva: só recebe o que o termômetro já transmite a cada ~10 s. Só o endereço configurado conta,
/// para um termômetro do vizinho não entrar. Com o Bluetooth desligado o Windows para a varredura; tenta de novo a cada minuto.
/// </remarks>
public sealed class RoomSensorService : IDisposable
{
    private static readonly TimeSpan Retentar = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private readonly System.Threading.Timer _retentar;
    private BluetoothLEAdvertisementWatcher? _watcher;
    private ulong? _endereco;
    // Cópia sem Nullable para o callback do Bluetooth: leitura de 8 bytes alinhada é atômica no x64.
    private ulong _alvo;
    private string? _ultimoErro;

    public RoomSensorService() => _retentar = new System.Threading.Timer(_ => Iniciar(), null, Timeout.Infinite, Timeout.Infinite);

    private volatile RoomSensorTracker _tracker = new();

    public RoomSensorTracker Tracker => _tracker;

    private sealed record Achado(string Id, ulong Endereco, RoomReading Leitura, short Rssi);

    private readonly Lock _buscaLock = new();
    private readonly Dictionary<ulong, Achado> _achados = [];
    private CancellationTokenSource? _busca;

    /// <summary>Procura termômetros por perto até <paramref name="prazo"/>, chamando <paramref name="aoMudar"/> com a lista.</summary>
    /// <returns>False quando o Windows não deixou escutar (Bluetooth desligado ou ausente).</returns>
    public async Task<bool> SearchAsync(TimeSpan prazo, Action<IReadOnlyList<TermometroAchado>> aoMudar)
    {
        CancellationTokenSource cts;
        lock (_buscaLock)
        {
            _busca?.Cancel();
            cts = _busca = new CancellationTokenSource(prazo);
            _achados.Clear();
        }
        var falhou = false;
        var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
        w.Received += (_, e) =>
        {
            if (Decodificar(e) is not { } leitura) return;
            IReadOnlyList<TermometroAchado> lista;
            lock (_buscaLock)
            {
                if (cts.IsCancellationRequested) return;
                var id = _achados.TryGetValue(e.BluetoothAddress, out var antes) ? antes.Id : $"t{_achados.Count + 1}";
                _achados[e.BluetoothAddress] = new Achado(id, e.BluetoothAddress, leitura, e.RawSignalStrengthInDBm);
                lista = [.. _achados.Values.Select(a => new TermometroAchado(a.Id, $"{a.Endereco & 0xFFFF:X4}", a.Leitura, a.Rssi))];
            }
            aoMudar(lista);
        };
        w.Stopped += (_, e) =>
        {
            if (e.Error == Windows.Devices.Bluetooth.BluetoothError.Success) return;
            falhou = true;
            cts.Cancel();
        };
        try
        {
            w.Start();
            await Task.Delay(Timeout.InfiniteTimeSpan, cts.Token).ContinueWith(_ => { }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Write($"Busca de termômetro: não deu para escutar o Bluetooth ({ex.GetType().Name}).");
            return false;
        }
        finally
        {
            try { w.Stop(); } catch (Exception) { }
        }
        return !falhou;
    }

    public void CancelSearch()
    {
        lock (_buscaLock) _busca?.Cancel();
    }

    public string? EnderecoDoAchado(string id)
    {
        lock (_buscaLock) return _achados.Values.FirstOrDefault(a => a.Id == id) is { } a ? $"{a.Endereco:X12}" : null;
    }

    /// <summary>Liga, troca ou desliga a escuta conforme o settings.json.</summary>
    public void Configure(MesaSettings? mesa)
    {
        var endereco = mesa?.EnderecoBluetooth();
        lock (_lock)
        {
            if (endereco == _endereco) return;
            Parar();
            _endereco = endereco;
            _alvo = endereco ?? 0;
            _tracker = new RoomSensorTracker();
            // Escolhido agora na busca: a leitura que apareceu na lista já vale, sem esperar o próximo anúncio.
            lock (_buscaLock)
                if (endereco is { } e && _achados.TryGetValue(e, out var achado)) _tracker.Offer(achado.Leitura);
        }
        if (mesa is not null && endereco is null) Log.Write("Termômetro da mesa: endereço Bluetooth inválido no settings.json.");
        if (endereco is not null) Iniciar();
    }

    private void Iniciar()
    {
        lock (_lock)
        {
            if (_endereco is null || _watcher is { Status: BluetoothLEAdvertisementWatcherStatus.Started }) return;
            Parar();
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            w.Received += Recebido;
            w.Stopped += (_, e) =>
            {
                if (e.Error == Windows.Devices.Bluetooth.BluetoothError.Success) return;
                Registrar($"Termômetro da mesa: o Windows parou a escuta Bluetooth ({e.Error}); tento de novo em 1 min.");
                try { _retentar.Change(Retentar, Timeout.InfiniteTimeSpan); }
                catch (ObjectDisposedException) { }
            };
            try
            {
                w.Start();
                _watcher = w;
                Registrar(null);
                Log.Write("Termômetro da mesa: escutando o Bluetooth.");
            }
            catch (Exception ex)
            {
                Registrar($"Termômetro da mesa: não deu para escutar o Bluetooth ({ex.GetType().Name}); tento de novo em 1 min.");
                _retentar.Change(Retentar, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void Recebido(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        if (_alvo == 0 || e.BluetoothAddress != _alvo) return;
        if (Decodificar(e) is { } leitura) Tracker.Offer(leitura);
    }

    private static RoomReading? Decodificar(BluetoothLEAdvertisementReceivedEventArgs e)
    {
        foreach (var m in e.Advertisement.ManufacturerData)
        {
            var dados = new byte[m.Data.Length];
            using (var r = DataReader.FromBuffer(m.Data)) r.ReadBytes(dados);
            if (GoveeH5075.Decode(m.CompanyId, dados, DateTimeOffset.UtcNow) is { } leitura) return leitura;
        }
        return null;
    }

    /// <summary>Loga só quando o erro muda: com o Bluetooth desligado a falha se repete a cada minuto.</summary>
    private void Registrar(string? erro)
    {
        if (erro == _ultimoErro) return;
        _ultimoErro = erro;
        if (erro is not null) Log.Write(erro);
    }

    private void Parar()
    {
        if (_watcher is null) return;
        _watcher.Received -= Recebido;
        try { _watcher.Stop(); } catch (Exception) { }
        _watcher = null;
    }

    public void Dispose()
    {
        CancelSearch();
        _retentar.Dispose();
        lock (_lock) Parar();
    }
}

/// <summary>Termômetro visto na busca; o endereço completo não sai do serviço.</summary>
public sealed record TermometroAchado(string Id, string Final, RoomReading Leitura, short Rssi);
