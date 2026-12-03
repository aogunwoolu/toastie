using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using Vortice.MediaFoundation;

namespace Toastie.Recording;

public sealed record Device(string Id, string Name);

/// <summary>Microphones and cameras plugged into this PC, listed fresh each time.</summary>
public static class Devices
{
    public static IReadOnlyList<Device> Microphones()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            return e.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, DeviceState.Active)
                .Select(d => new Device(d.ID, d.FriendlyName)).ToList();
        }
        catch { return Array.Empty<Device>(); }
    }

    public static IReadOnlyList<Device> Cameras()
    {
        try
        {
            Media.Start();
            using var all = MediaFactory.MFEnumVideoDeviceSources();
            var list = new List<Device>();
            foreach (var a in all)
            {
                using (a)
                {
                    var link = a.GetAllocatedString(CaptureDeviceAttributeKeys.SourceTypeVidcapSymbolicLink);
                    var name = a.GetAllocatedString(CaptureDeviceAttributeKeys.FriendlyName);
                    if (link is not null) list.Add(new Device(link, name ?? "Camera"));
                }
            }
            return list;
        }
        catch { return Array.Empty<Device>(); }
    }

    public static MMDevice? Microphone(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        try
        {
            using var e = new MMDeviceEnumerator();
            return e.GetDevice(id);
        }
        catch { return null; }
    }
}
