using System.Runtime.InteropServices;
using MeuClima.Core.Sensors;

namespace MeuClima.Host;

/// <summary>Uso da placa NVIDIA lido pela biblioteca do driver, uma vez por minuto e só enquanto uma regra precisa.</summary>
/// <remarks>Fora da avaliação das regras: a chamada pode acordar a placa e demorar. Sem placa NVIDIA, não há leitura.</remarks>
public sealed class GpuMonitor : IDisposable
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);
    private readonly Lock _lock = new();
    private readonly Lock _nvml = new();
    private readonly TimeProvider _clock;
    private readonly Timer _timer;
    private CargaGpu _carga = new();
    private bool _ligado, _iniciada, _semPlaca, _fechado;
    private bool? _ultimoLog;

    public GpuMonitor(TimeProvider clock)
    {
        _clock = clock;
        _timer = new Timer(_ => Medir());
    }

    public bool? EmCarga(DateTimeOffset agora)
    {
        lock (_lock) return _carga.EmCarga(agora);
    }

    /// <summary>Liga ou desliga a leitura; desligada, a placa fica livre para dormir.</summary>
    public void Usar(bool ligar)
    {
        lock (_lock)
        {
            if (_ligado == ligar || _fechado) return;
            _ligado = ligar;
            _carga = new CargaGpu();
            _ultimoLog = null;
            _timer.Change(ligar ? TimeSpan.Zero : Timeout.InfiniteTimeSpan, ligar ? Intervalo : Timeout.InfiniteTimeSpan);
        }
    }

    private void Medir()
    {
        // Leitura anterior ainda presa no driver: não empilha.
        if (!_nvml.TryEnter()) return;
        try
        {
            if (_fechado || _semPlaca || LerUso() is not { } uso) return;
            lock (_lock)
            {
                if (!_ligado) return;
                var agora = _clock.GetUtcNow();
                _carga.Ler(agora, uso);
                if (_carga.EmCarga(agora) is not { } emCarga || emCarga == _ultimoLog) return;
                _ultimoLog = emCarga;
                Log.Write($"GPU {(emCarga ? "em carga" : "ociosa")} ({uso}% agora).");
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _semPlaca = true;
            Log.Write("GPU: sem o driver da NVIDIA; o Ausente usa o limite da GPU em carga.");
        }
        finally { _nvml.Exit(); }
    }

    /// <summary>Uso da placa mais ocupada, em %; null se o driver não respondeu agora.</summary>
    private uint? LerUso()
    {
        if (!_iniciada && nvmlInit_v2() != 0) return null;
        _iniciada = true;
        if (nvmlDeviceGetCount_v2(out var n) != 0) return Reiniciar();
        uint? maior = null;
        for (uint i = 0; i < n; i++)
            if (nvmlDeviceGetHandleByIndex_v2(i, out var placa) == 0 && nvmlDeviceGetUtilizationRates(placa, out var uso) == 0)
                maior = Math.Max(maior ?? 0, uso.Gpu);
        return maior ?? Reiniciar();
    }

    /// <summary>Driver atualizado ou reiniciado invalida a sessão: a próxima leitura abre outra.</summary>
    private uint? Reiniciar()
    {
        nvmlShutdown();
        _iniciada = false;
        return null;
    }

    public void Dispose()
    {
        _fechado = true;
        // Sem fechar a sessão do driver: o processo está saindo, e a chamada poderia travar a saída.
        _timer.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Uso
    {
        public uint Gpu;
        public uint Memoria;
    }

    // Só de System32, onde o driver instala: uma nvml.dll em outra pasta não é carregada.
    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlInit_v2();

    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlShutdown();

    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetCount_v2(out uint quantas);

    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint indice, out IntPtr placa);

    [DllImport("nvml.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetUtilizationRates(IntPtr placa, out Uso uso);
}
