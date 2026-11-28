using System.Globalization;
using System.Text.RegularExpressions;
namespace HyperSearch;
internal sealed class SessionStats {
 DateTime started, lastLine, lastStatus, lastPower, lastPhase;
 decimal? previousWatts;
 string phase="";
 internal decimal Kwh {get;private set;}
 internal decimal? Average {get;private set;}
 internal decimal? MaxTemp {get;private set;}
 internal long? Accepted {get;private set;}
 internal int Deferrals {get;private set;}
 internal int WatcherErrors {get;private set;}
 internal int Reconnects {get;private set;}
 internal int WorkUnavailable {get;private set;}
 internal decimal Peak {get;private set;}
 DateTime? first;
 internal void Reset(DateTime now){started=now;lastLine=lastStatus=lastPhase=DateTime.MinValue;phase="";Kwh=0;Average=MaxTemp=null;Accepted=null;Deferrals=WatcherErrors=Reconnects=WorkUnavailable=0;Peak=0;first=null;BreakPower();}
 internal void BreakPower(){previousWatts=null;lastPower=DateTime.MinValue;}
 internal void Power(decimal watts,decimal temp,DateTime now){
  if(watts<0)return;
  if(previousWatts is decimal previous){decimal seconds=(decimal)(now-lastPower).TotalSeconds;if(seconds>0&&seconds<=8)Kwh+=(previous+watts)/2*seconds/3600000m;}
  previousWatts=watts;lastPower=now;MaxTemp=MaxTemp.HasValue?Math.Max(MaxTemp.Value,temp):temp;
 }
 static decimal? Num(string v)=>decimal.TryParse(v.Replace(',','.'),NumberStyles.Number,CultureInfo.InvariantCulture,out var d)?d:null;
 internal void Observe(string line,DateTime now){
  lastLine=now;
  var m=Regex.Match(line,@"SHARES:\s*(\d+)/(\d+)\s*\(R:(\d+)\)\s*\|\s*(?:\[[^\]]+\]\s*)?([\d.,]+)\s*it/s(?:\s*\|\s*([\d.,]+)\s*avg it/s)?",RegexOptions.IgnoreCase);
  if(m.Success){
   lastStatus=now;Average=Num(m.Groups[5].Value);Peak=Math.Max(Peak,Num(m.Groups[4].Value)??0);
   if(long.TryParse(m.Groups[2].Value,out long count)){Accepted=count;if(count>0&&first==null)first=now;}
  }
  if(line.Contains("Ant result deferred",StringComparison.OrdinalIgnoreCase)){Deferrals++;Set("Проверка решений • повтор",now);}
  else if(line.Contains("solution watcher event failed",StringComparison.OrdinalIgnoreCase)){WatcherErrors++;Set("Задержка чтения решения",now);}
  else if(line.Contains("ant trainer tunnel connected",StringComparison.OrdinalIgnoreCase)){Reconnects++;Set("Соединение с тренером",now);}
  else if(line.Contains("Ant work unavailable",StringComparison.OrdinalIgnoreCase)||line.Contains("Ant stream ended",StringComparison.OrdinalIgnoreCase)||line.Contains("Ant stream closed",StringComparison.OrdinalIgnoreCase)){WorkUnavailable++;Set("Ожидание задания / связи",now);}
  else if(line.Contains("designed finder:",StringComparison.OrdinalIgnoreCase)||line.Contains("keepAlive slice",StringComparison.OrdinalIgnoreCase)){Set("Поиск кандидатов",now);}
  else if(line.Contains("Ant work started",StringComparison.OrdinalIgnoreCase)||line.Contains("Ant work replaced",StringComparison.OrdinalIgnoreCase)){Set("Поиск • новое задание",now);}
  else if(line.Contains("Submission backlog detected",StringComparison.OrdinalIgnoreCase)){Set("Очередь отправки",now);}
  else if(line.Contains("Submission backlog cleared",StringComparison.OrdinalIgnoreCase)){Set("Очередь отправлена",now);}
 }
 void Set(string value,DateTime now){phase=value;lastPhase=now;}
 internal string Status(DateTime now){
  if(lastLine==DateTime.MinValue)return "JetSki • запуск";
  if(now-lastLine>TimeSpan.FromSeconds(45))return "JetSki • нет свежего журнала";
  if(now-lastPhase<=TimeSpan.FromSeconds(45))return "JetSki • "+phase;
  return now-lastStatus<=TimeSpan.FromSeconds(45)?"JetSki • отчёт получен":"JetSki • журнал активен";
 }
 internal string Summary()=>started==default?"Сеанс не измерялся":FormattableString.Invariant($"Сеанс: SHARES (второй счётчик) {Accepted?.ToString()??"нет данных"}; пик {Peak} it/s; энергия GPU по доступным замерам {Kwh:F4} кВт·ч; max GPU {MaxTemp?.ToString()??"—"} °C; первое подтверждение {(first.HasValue?(first.Value-started).TotalSeconds.ToString("F0",CultureInfo.InvariantCulture):"—")} с; повторов проверки {Deferrals}; ошибки чтения {WatcherErrors}; подключения {Reconnects}; события недоступности {WorkUnavailable}.");
 internal static bool SelfTest(){
  var t=new DateTime(2026,11,28,12,0,0,DateTimeKind.Utc);var s=new SessionStats();s.Reset(t);
  s.Observe("E:241 | SHARES: 3/2 (R:0) | [CUDA] 26 it/s | 34 avg it/s",t);
  s.Observe("Ant result deferred (verifier capacity, retry 1/4)",t.AddSeconds(1));
  s.Observe("solution watcher event failed",t.AddSeconds(2));
  s.Power(100,50,t);s.Power(100,60,t.AddSeconds(4));s.Power(100,61,t.AddSeconds(10));s.Power(100,62,t.AddSeconds(40));
  return s.Accepted==2&&s.Peak==26&&s.Average==34&&s.Deferrals==1&&s.WatcherErrors==1&&s.MaxTemp==62&&Math.Abs(s.Kwh-1000m/3600000m)<0.00000001m&&s.Status(t.AddSeconds(3)).Contains("чтения")&&s.Status(t.AddSeconds(60)).Contains("нет свежего");
 }
}
