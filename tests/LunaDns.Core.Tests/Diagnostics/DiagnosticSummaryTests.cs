using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using LunaDns.Core.Diagnostics;
using LunaDns.Core.Dns;
using LunaDns.Core.Probing;

namespace LunaDns.Core.Tests.Diagnostics;

public sealed class DiagnosticSummaryTests
{
    private static readonly Regex Ipv4 = new(@"\d+\.\d+\.\d+\.\d+", RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1));

    private static HandshakeOutcome Fail(int ms) => new(HandshakeFailure.TlsTimeout, AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(ms));

    private static ProbeResult Probe(string host, ProbeVerdict verdict) =>
        new(host, verdict, [IPAddress.Parse("127.0.0.1"), IPAddress.Parse("2001:db8::1")], [IPAddress.Parse("23.1.2.3")], true,
            Fail(3000), HandshakeOutcome.Ok(AddressFamily.InterNetwork, TimeSpan.FromMilliseconds(41)));

    private static DiagnosticSummaryInput Input(TuneResult? tune = null, IReadOnlyList<ProbeResult>? probe = null) =>
        new("0.16.0", "Windows 10 Pro", TuningText.Summary(DohProvider.Cloudflare, TuneCandidate.Default), true, false,
            probe ?? [Probe("store.steampowered.com", ProbeVerdict.SniFiltered), Probe("steamcommunity.com", ProbeVerdict.Ok)], tune);

    [Fact]
    public void Summary_names_version_os_tuning_switches_hosts_and_reasons()
    {
        var text = DiagnosticSummary.Build(Input());

        Assert.Contains("0.16.0", text, StringComparison.Ordinal);
        Assert.Contains("Windows 10 Pro", text, StringComparison.Ordinal);
        Assert.Contains("FirstByte · 0 ms · Cloudflare", text, StringComparison.Ordinal);
        Assert.Contains("Định tuyến DNS: bật · Proxy SNI: tắt", text, StringComparison.Ordinal);
        Assert.Contains("store.steampowered.com: SniFiltered (thường: TlsTimeout 3000 ms v4, cắt gói: Ok 41 ms v4)", text, StringComparison.Ordinal);
        Assert.Contains("Tìm cấu hình: chưa chạy", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Summary_never_leaks_addresses_and_stays_within_fifteen_lines()
    {
        var many = Enumerable.Range(0, 30).Select(i => Probe($"h{i}.example", ProbeVerdict.Ok)).ToList();
        var tune = new TuneResult(TuneOutcome.Found, DohProvider.Quad9, new TuneCandidate(new(LunaDns.Core.Tls.SplitMode.MidSni, true), 10),
            ProbeRemedies.SniProxy, many, [], [], [new(TuneCandidate.Default, [new("h0.example", Fail(1))])]);

        var text = DiagnosticSummary.Build(Input(tune, many));

        Assert.True(text.Split('\n').Length <= 15);
        Assert.DoesNotMatch(Ipv4, text);
        Assert.DoesNotContain("2001", text, StringComparison.Ordinal);
        Assert.DoesNotContain("::", text, StringComparison.Ordinal);
        Assert.Contains("MidSni + tách record · 10 ms · Quad9", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DohProvider.Cloudflare, "FirstByte · 0 ms · Cloudflare")]
    [InlineData(DohProvider.Custom, "FirstByte · 0 ms · Tự nhập")]
    public void Tuning_text_names_the_doh_provider_without_urls(DohProvider doh, string expected) =>
        Assert.Equal(expected, TuningText.Summary(doh, TuneCandidate.Default));

    [Fact]
    public void Describe_prints_no_address_without_timing() =>
        Assert.Equal("NoAddress", TuningText.Describe(new HandshakeOutcome(HandshakeFailure.NoAddress, AddressFamily.InterNetwork, TimeSpan.Zero)));

    [Fact]
    public void Tuning_text_marks_record_splitting() =>
        Assert.Equal("FirstByte + tách record · 10 ms · Quad9",
            TuningText.Summary(DohProvider.Quad9, new TuneCandidate(new(LunaDns.Core.Tls.SplitMode.FirstByte, true), 10)));
}
