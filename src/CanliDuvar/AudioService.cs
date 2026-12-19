using System.Globalization;
using System.Text;
using NAudio.Dsp;
using NAudio.Wave;

namespace CanliDuvar;

/// <summary>
/// Bilgisayarda çalan sesi (WASAPI loopback, Discord/OBS'in de kullandığı standart Windows özelliği) dinleyip
/// 128 bantlık spektrum çıkarır. Sadece müziğe tepki veren bir duvar kâğıdı ekrandayken ve oynarken açıktır.
/// Çıktı: 0..1 arası 128 değer (livelyAudioListener adlı yaygın biçimle de uyumlu).
/// </summary>
internal sealed class AudioService : IDisposable
{
    private const int N = 2048, M = 11, Bands = 128;
    private const float FMin = 30f, FMax = 16000f;

    private WasapiLoopbackCapture? _cap;
    private readonly float[] _ring = new float[N];
    private readonly Complex[] _fft = new Complex[N];
    private readonly float[] _bands = new float[Bands];
    private readonly float[] _window = new float[N];
    private int _pos;
    private float _peak = 0.01f;
    private long _lastSend;
    private int _intervalMs = 33;

    /// <summary>JSON hazır spektrum mesajı. Ses yakalama iş parçacığından çağrılır.</summary>
    public event Action<string>? Spectrum;

    public bool Running => _cap != null;

    public AudioService()
    {
        for (int i = 0; i < N; i++) _window[i] = 0.5f * (1 - MathF.Cos(2 * MathF.PI * i / (N - 1)));
    }

    public void Start(int fps)
    {
        if (_cap != null) return;
        _intervalMs = 1000 / Math.Clamp(fps, 10, 60);
        try
        {
            var cap = new WasapiLoopbackCapture();
            cap.DataAvailable += OnData;
            cap.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) Log.Write("Ses yakalama durdu: " + e.Exception.Message);
                if (ReferenceEquals(_cap, cap)) _cap = null; // bir sonraki kontrolde yeniden başlar (ör. kulaklık değişti)
                try { cap.Dispose(); } catch { }
            };
            _cap = cap;
            cap.StartRecording();
            Log.Write($"Ses dinleme başladı ({cap.WaveFormat.SampleRate} Hz, {cap.WaveFormat.Channels} kanal)");
        }
        catch (Exception ex)
        {
            Log.Write("Ses dinleme başlatılamadı: " + ex.Message);
            _cap = null;
        }
    }

    public void Stop()
    {
        var c = _cap;
        _cap = null;
        if (c == null) return;
        try { c.StopRecording(); } catch { }
        Array.Clear(_bands);
        Log.Write("Ses dinleme durdu");
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiLoopbackCapture cap || !ReferenceEquals(cap, _cap)) return;
        var fmt = cap.WaveFormat;
        int ch = Math.Max(1, fmt.Channels), bytes = fmt.BitsPerSample / 8;
        if (bytes != 4 && bytes != 2) return;
        int frameSize = bytes * ch, frames = e.BytesRecorded / frameSize;
        var buf = e.Buffer;
        for (int f = 0, off = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < ch; c++, off += bytes)
                sum += bytes == 4 ? BitConverter.ToSingle(buf, off) : BitConverter.ToInt16(buf, off) / 32768f;
            _ring[_pos] = sum / ch;
            _pos = (_pos + 1) & (N - 1);
        }

        long now = Environment.TickCount64;
        if (now - _lastSend < _intervalMs) return;
        _lastSend = now;
        Compute(fmt.SampleRate);
        Spectrum?.Invoke(ToJson());
    }

    private void Compute(int sampleRate)
    {
        for (int i = 0; i < N; i++)
        {
            _fft[i].X = _ring[(_pos + i) & (N - 1)] * _window[i];
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, M, _fft);

        float binHz = (float)sampleRate / N, frameMax = 0;
        Span<float> mags = stackalloc float[Bands];
        for (int b = 0; b < Bands; b++)
        {
            float f0 = FMin * MathF.Pow(FMax / FMin, (float)b / Bands);
            float f1 = FMin * MathF.Pow(FMax / FMin, (float)(b + 1) / Bands);
            int i0 = Math.Max(1, (int)(f0 / binHz)), i1 = Math.Min(N / 2 - 1, Math.Max(i0 + 1, (int)(f1 / binHz)));
            float m = 0;
            for (int i = i0; i < i1; i++)
                m = MathF.Max(m, MathF.Sqrt(_fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y));
            m *= 1f + b / 40f; // yüksek frekanslar doğal olarak zayıf, biraz dengele
            mags[b] = m;
            frameMax = MathF.Max(frameMax, m);
        }
        // otomatik kazanç: yavaşça düşen tepe değer
        _peak = MathF.Max(MathF.Max(_peak * 0.995f, frameMax), 0.002f);
        for (int b = 0; b < Bands; b++)
        {
            float v = MathF.Sqrt(Math.Clamp(mags[b] / _peak, 0f, 1f));
            _bands[b] = v > _bands[b] ? v : _bands[b] * 0.82f; // hızlı yüksel, yavaş düş
        }
    }

    private string ToJson()
    {
        var sb = new StringBuilder(1200);
        sb.Append("{\"type\":\"audio\",\"data\":[");
        for (int b = 0; b < Bands; b++)
        {
            if (b > 0) sb.Append(',');
            sb.Append(_bands[b].ToString("0.###", CultureInfo.InvariantCulture));
        }
        return sb.Append("]}").ToString();
    }

    public void Dispose() => Stop();
}
