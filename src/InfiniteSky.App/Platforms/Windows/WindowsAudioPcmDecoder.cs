#if WINDOWS
using System.Runtime.InteropServices;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Platforms.Windows;

/// <summary>
/// Windows native PCM decoder using Media Foundation (MFCreateSourceReaderFromURL).
/// Decodes representative mono float32 slices (~2s each at 20%, 50%, 75%) from MP3 and FLAC
/// files in-process with zero external binaries or NuGet dependencies.
/// </summary>
public sealed class WindowsAudioPcmDecoder : IAudioPcmDecoder
{
    private static readonly TimeSpan DecodeTimeout = TimeSpan.FromSeconds(10);
    private const double SliceDurationSeconds = 2.0;
    private const int MaxSamplesPerSlice = 192_000; // Safety cap (~2s at 96 kHz)
    private const uint MF_VERSION = 0x00020070;
    private const uint MFSTARTUP_NOSOCKET = 0x1;
    private const uint MF_SOURCE_READER_FIRST_AUDIO_STREAM = 0xFFFFFFFD;
    private const uint MF_SOURCE_READER_MEDIASOURCE = 0xFFFFFFFF;
    private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
    private const uint MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED = 0x00000020;

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFAudioFormat_Float = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid MF_PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

    private static readonly object MfInitLock = new();
    private static bool _mfInitialized;

    public bool IsSupported => true;

    public async Task<DecodedPcmSample?> DecodeSamplesAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(DecodeTimeout);
        var linkedToken = timeoutCts.Token;

        var decodeTask = Task.Run(() => DecodeInternal(filePath, linkedToken), ct);
        _ = decodeTask.ContinueWith(_ => timeoutCts.Dispose(), TaskScheduler.Default);

        try
        {
            return await decodeTask.WaitAsync(DecodeTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try { timeoutCts.Cancel(); } catch { }
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static void EnsureMfStarted()
    {
        if (_mfInitialized) return;
        lock (MfInitLock)
        {
            if (!_mfInitialized)
            {
                int hr = MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET);
                if (hr >= 0) _mfInitialized = true;
            }
        }
    }

    private static DecodedPcmSample? DecodeInternal(string filePath, CancellationToken ct)
    {
        EnsureMfStarted();

        IMFSourceReader? reader = null;
        IMFMediaType? targetType = null;
        IMFMediaType? currentType = null;

        try
        {
            int hr = MFCreateSourceReaderFromURL(filePath, IntPtr.Zero, out reader);
            if (hr < 0 || reader == null)
                return null;

            // Request uncompressed IEEE float32 PCM on the first audio stream.
            hr = MFCreateMediaType(out targetType);
            if (hr < 0 || targetType == null)
                return null;

            targetType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            targetType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_Float);

            hr = reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, IntPtr.Zero, targetType);
            if (hr < 0)
                return null;

            hr = reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, out currentType);
            if (hr < 0 || currentType == null)
                return null;

            currentType.GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint sampleRate);
            currentType.GetUINT32(MF_MT_AUDIO_NUM_CHANNELS, out uint channels);
            if (sampleRate < 8000) sampleRate = 44100;
            if (channels < 1) channels = 2;

            // Read duration (in 100-nanosecond units) if available.
            double durationSeconds = 0;
            try
            {
                var pv = new PropVariant();
                if (reader.GetPresentationAttribute(MF_SOURCE_READER_MEDIASOURCE, MF_PD_DURATION, ref pv) >= 0)
                {
                    if (pv.vt == 21) // VT_UI8
                        durationSeconds = pv.uhVal / 10_000_000.0;
                    else if (pv.vt == 20) // VT_I8
                        durationSeconds = pv.hVal / 10_000_000.0;
                    PropVariantClear(ref pv);
                }
            }
            catch
            {
                // Duration attribute is optional
            }

            // Pick up to 3 representative slice positions across the active middle of the track.
            double[] sliceStarts = durationSeconds >= 12.0
                ? new[] { durationSeconds * 0.20, durationSeconds * 0.50, durationSeconds * 0.75 }
                : new[] { 0.0 };

            int targetSamplesPerSlice = Math.Min(MaxSamplesPerSlice, (int)(sampleRate * SliceDurationSeconds));
            var monoList = new List<float>(targetSamplesPerSlice * sliceStarts.Length);

            foreach (var startSec in sliceStarts)
            {
                ct.ThrowIfCancellationRequested();

                if (startSec > 0.1)
                {
                    var seekPv = PropVariant.FromInt64((long)(startSec * 10_000_000.0));
                    int seekHr = reader.SetCurrentPosition(Guid.Empty, ref seekPv);
                    if (seekHr < 0)
                    {
                        // Missing/corrupt seek table: stop seeking extra slices if we already have audio.
                        if (monoList.Count >= 4096)
                            break;
                    }
                }

                int collectedForSlice = 0;
                int guardReads = 0;
                int consecutiveEmptyReads = 0;

                while (collectedForSlice < targetSamplesPerSlice && guardReads < 400 && consecutiveEmptyReads < 32)
                {
                    ct.ThrowIfCancellationRequested();
                    guardReads++;

                    hr = reader.ReadSample(
                        MF_SOURCE_READER_FIRST_AUDIO_STREAM,
                        0,
                        out _,
                        out uint streamFlags,
                        out _,
                        out IMFSample? sample);

                    if (hr < 0)
                        break;

                    if ((streamFlags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0)
                    {
                        if (currentType != null)
                        {
                            Marshal.ReleaseComObject(currentType);
                            currentType = null;
                        }
                        if (reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, out currentType) >= 0 && currentType != null)
                        {
                            currentType.GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint newSr);
                            currentType.GetUINT32(MF_MT_AUDIO_NUM_CHANNELS, out uint newCh);
                            if (newSr >= 8000) sampleRate = newSr;
                            if (newCh >= 1) channels = newCh;
                        }
                    }

                    if (sample != null)
                    {
                        consecutiveEmptyReads = 0;
                        IMFMediaBuffer? buffer = null;
                        try
                        {
                            if (sample.ConvertToContiguousBuffer(out buffer) >= 0 && buffer != null)
                            {
                                if (buffer.Lock(out IntPtr dataPtr, out _, out uint currentLength) >= 0 && currentLength >= 4)
                                {
                                    try
                                    {
                                        int floatCount = (int)(currentLength / 4);
                                        int frameCount = floatCount / (int)channels;
                                        if (frameCount > 0)
                                        {
                                            var temp = new float[floatCount];
                                            Marshal.Copy(dataPtr, temp, 0, floatCount);

                                            int ch = (int)channels;
                                            int toTake = Math.Min(frameCount, targetSamplesPerSlice - collectedForSlice);
                                            for (int f = 0; f < toTake; f++)
                                            {
                                                float sum = 0f;
                                                int baseIdx = f * ch;
                                                for (int c = 0; c < ch; c++)
                                                    sum += temp[baseIdx + c];
                                                monoList.Add(sum / ch);
                                            }
                                            collectedForSlice += toTake;
                                        }
                                    }
                                    finally
                                    {
                                        buffer.Unlock();
                                    }
                                }
                            }
                        }
                        finally
                        {
                            if (buffer != null) Marshal.ReleaseComObject(buffer);
                            Marshal.ReleaseComObject(sample);
                        }
                    }
                    else
                    {
                        consecutiveEmptyReads++;
                    }

                    if ((streamFlags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                        break;
                }
            }

            if (monoList.Count < 4096)
                return null;

            return new DecodedPcmSample
            {
                SampleRate = (int)sampleRate,
                Channels = (int)channels,
                MonoSamples = monoList.ToArray(),
                TotalDurationSeconds = durationSeconds
            };
        }
        catch
        {
            return null;
        }
        finally
        {
            try { if (currentType != null) Marshal.ReleaseComObject(currentType); } catch { }
            try { if (targetType != null) Marshal.ReleaseComObject(targetType); } catch { }
            try { if (reader != null) Marshal.ReleaseComObject(reader); } catch { }
        }
    }

    #region Media Foundation P/Invoke & COM Interfaces

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(
        [MarshalAs(UnmanagedType.LPWStr)] string pwszURL,
        IntPtr pAttributes,
        out IMFSourceReader ppSourceReader);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public long hVal;
        [FieldOffset(8)] public ulong uhVal;

        public static PropVariant FromInt64(long value) => new() { vt = 20, hVal = value }; // VT_I8
    }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        [PreserveSig] int GetItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pValue);
        [PreserveSig] int GetItemType([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pType);
        [PreserveSig] int CompareItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr Value, out bool pbResult);
        [PreserveSig] int Compare(IMFAttributes pTheirs, uint MatchType, out bool pbResult);
        [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint punValue);
        [PreserveSig] int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out ulong punValue);
        [PreserveSig] int GetDouble([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out double pfValue);
        [PreserveSig] int GetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out Guid pguidValue);
        [PreserveSig] int GetStringLength([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pcchLength);
        [PreserveSig] int GetString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] int GetAllocatedString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] int GetBlobSize([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] int GetBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] int GetAllocatedBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] int GetUnknown([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        [PreserveSig] int SetItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr Value);
        [PreserveSig] int DeleteItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
        [PreserveSig] int SetDouble([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
        [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType : IMFAttributes
    {
        [PreserveSig] new int GetItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pType);
        [PreserveSig] new int CompareItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr Value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, uint MatchType, out bool pbResult);
        [PreserveSig] new int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        [PreserveSig] new int SetItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr Value);
        [PreserveSig] new int DeleteItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
        [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
        [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample : IMFAttributes
    {
        [PreserveSig] new int GetItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pType);
        [PreserveSig] new int CompareItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr Value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, uint MatchType, out bool pbResult);
        [PreserveSig] new int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        [PreserveSig] new int SetItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr Value);
        [PreserveSig] new int DeleteItem([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPStruct)] Guid guidValue);
        [PreserveSig] int SetString([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] int SetBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, IntPtr pBuf, uint cbBufSize);
        [PreserveSig] int SetUnknown([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidKey, [In, MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint pcItems);
        [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] int CopyAllItems(IMFAttributes pDest);

        // IMFSample methods
        [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
        [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
        [PreserveSig] int GetSampleTime(out long phnsSampleTime);
        [PreserveSig] int SetSampleTime(long hnsSampleTime);
        [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
        [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
        [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
        [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint dwStreamIndex, out bool pfSelected);
        [PreserveSig] int SetStreamSelection(uint dwStreamIndex, bool fSelected);
        [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
        [PreserveSig] int SetCurrentPosition([In, MarshalAs(UnmanagedType.LPStruct)] Guid guidTimeFormat, ref PropVariant varPosition);
        [PreserveSig] int ReadSample(uint dwStreamIndex, uint dwControlFlags, out uint pdwActualStreamIndex, out uint pdwStreamFlags, out long pllTimestamp, out IMFSample? ppSample);
        [PreserveSig] int Flush(uint dwStreamIndex);
        [PreserveSig] int GetServiceForStream(uint dwStreamIndex, [In, MarshalAs(UnmanagedType.LPStruct)] Guid guidService, [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppvObject);
        [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, [In, MarshalAs(UnmanagedType.LPStruct)] Guid guidAttribute, ref PropVariant pvarAttribute);
    }

    #endregion
}
#endif
