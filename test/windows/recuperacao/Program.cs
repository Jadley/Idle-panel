using System;
using PainelPokeIdle;

var left = new Recovery();
var right = new Recovery();
var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
void Check(bool ok, string step) { if (!ok) throw new Exception(step); }
void At(Recovery account, int seconds, string state, bool auto = true) =>
    account.Observe(state, start.AddSeconds(seconds), auto);

At(left, 0, "connected"); At(right, 0, "connected");
At(left, 1, "disconnected"); Check(left.Alert && !left.Reload, "primeira queda");
At(left, 30, "disconnected"); Check(!left.Alert && !left.Reload, "primeiro prazo");
At(left, 31, "disconnected"); Check(left.Reload && !right.Reload, "recarga individual");
At(left, 32, "loading"); At(left, 33, "error"); At(left, 64, "error");
Check(!left.Reload, "aumento do intervalo");
At(left, 93, "error"); Check(left.Reload, "segunda tentativa");
At(left, 94, "offline"); At(left, 400, "offline"); Check(!left.Reload, "pausa sem conexão");
At(left, 401, "connected"); At(left, 402, "disconnected"); Check(left.Alert, "nova queda");
At(left, 403, "connected"); At(left, 450, "connected"); Check(!left.Reload, "reconexão");
At(left, 451, "attention"); Check(left.Alert && !left.Reload, "aviso do jogo");
At(left, 601, "login"); Check(!left.Reload, "login");
At(left, 602, "error", false); At(left, 700, "error", false); Check(!left.Reload, "recarga desativada");
At(left, 701, "disconnected"); At(left, 702, "external"); At(left, 780, "external");
Check(!left.Reload, "verificação de acesso");
Console.WriteLine("Recuperação, prazos, perfis e pausas OK.");
