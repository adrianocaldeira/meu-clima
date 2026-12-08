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
        foreach (var m in e.Advertisement.ManufacturerData)
        {
            var dados = new byte[m.Data.Length];
            using (var r = DataReader.FromBuffer(m.Data)) r.ReadBytes(dados);
            if (GoveeH5075.Decode(m.CompanyId, dados, DateTimeOffset.UtcNow) is { } leitura) Tracker.Offer(leitura);
        }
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
        _retentar.Dispose();
        lock (_lock) Parar();
    }
}
