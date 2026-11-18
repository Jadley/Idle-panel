using System;

namespace PainelPokeIdle;

internal sealed class Recovery
{
    private static readonly int[] Delays = { 30, 60, 120, 180 };
    private int attempts;
    private bool playing, reported;
    private DateTime? retryAt;
    public bool Alert { get; private set; }
    public bool Reload { get; private set; }
    public string Text { get; private set; } = "Carregando…";

    public void Observe(string state, DateTime now, bool autoReload)
    {
        Alert = Reload = false;
        Text = state switch {
            "connected" => "Conectada", "login" => "Entre no jogo",
            "offline" => "Sem internet", "disconnected" => "Conexão interrompida",
            "attention" => "Confira o aviso do jogo", "error" => "Falha ao carregar",
            "external" => "Página de acesso", _ => "Carregando…"
        };
        switch (state)
        {
            case "connected":
            case "login":
            case "attention":
                Alert = playing && state != "connected";
                playing = state == "connected";
                reported = false;
                attempts = 0;
                retryAt = null;
                break;
            case "offline":
            case "error":
            case "disconnected":
                Alert = !reported;
                reported = true;
                if (!autoReload || state == "offline") { retryAt = null; break; }
                retryAt ??= now.AddSeconds(Delays[Math.Min(attempts, Delays.Length - 1)]);
                if (now >= retryAt)
                {
                    attempts++;
                    retryAt = null;
                    Reload = true;
                }
                else Text += " · recarga em " + (int)Math.Ceiling((retryAt.Value - now).TotalSeconds) + "s";
                break;
            default:
                retryAt = null;
                break;
        }
    }
}
