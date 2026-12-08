# Spool Cleaner

Служба Windows, которая:

1. **стартует вместе с системой** (автозапуск, `LocalSystem`, без отложенного старта);
2. **очищает папку очереди печати** `C:\Windows\System32\spool\PRINTERS` (список папок настраивается);
3. **проверяет права доступа** к папке и, если нужно, **восстанавливает полный доступ для группы «Все»** —
   ровно то, что видно на скриншоте вкладки «Безопасность» свойств `PRINTERS`.

Права задаются по SID `S-1-1-0` (Everyone / «Все»), поэтому утилита одинаково работает на русской
и английской Windows, где имена групп локализованы.

Сборка — GitHub Actions: тесты → self-contained single-file exe для `win-x64` и `win-arm64` → zip-архивы →
GitHub Release.

---

## Что делает служба

| Шаг | Описание |
|-----|----------|
| Очистка | Удаляет файлы `*.SPL`, `*.SHD` и прочие из `spool\PRINTERS`. Файлы моложе `MinFileAgeSeconds` не трогает, чтобы не сломать задание, которое печатается прямо сейчас. |
| Права | Читает ACL папки. Если «Все» нет в списке или нет `FullControl` — добавляет разрешение с наследованием на подпапки/файлы и проверяет результат. Также снимает «защиту наследования», если кто-то её включил. |
| Периодичность | Проход сразу при старте службы, далее каждые `IntervalSeconds` (по умолчанию 300 с). |
| Отчёт | `%ProgramData%\SpoolCleaner\last-report.json` + логи `%ProgramData%\SpoolCleaner\logs\spool-cleaner-*.log` (хранятся `LogRetainDays` дней). |
| Надёжность | Автоперезапуск при падении (SCM failure actions), `sc failure reset= 3600 actions= restart/60000/restart/60000`. |

## Установка

1. Скачайте `SpoolCleaner-win-x64.zip` из раздела **Releases** (или из артефактов сборки).
2. Распакуйте, например, в `C:\Program Files\SpoolCleaner`.
3. В **PowerShell от имени администратора**:

```powershell
.\SpoolCleaner.exe install      # установить + запустить службу
.\SpoolCleaner.exe status       # состояние и последний отчёт
.\SpoolCleaner.exe uninstall    # удалить службу
```

Или скриптом:

```powershell
powershell -ExecutionPolicy Bypass -File .\install-service.ps1
powershell -ExecutionPolicy Bypass -File .\uninstall-service.ps1
```

Ручные команды (эквивалент):

```cmd
sc.exe create SpoolCleaner binPath= "C:\Program Files\SpoolCleaner\SpoolCleaner.exe" start= auto obj= LocalSystem
sc.exe description SpoolCleaner "Очищает spool\PRINTERS и восстанавливает права"
sc.exe start SpoolCleaner
```

Утилита также умеет работать без службы — для разового ремонта:

```cmd
SpoolCleaner.exe clean      :: только удалить файлы очереди
SpoolCleaner.exe repair     :: только проверить/исправить права
SpoolCleaner.exe maintain   :: и то, и другое
```

## Настройка

`appsettings.json` рядом с exe (создаётся автоматически, если файла нет):

```json
{
  "Cleaner": {
    "Directories": [ "%SystemRoot%\\System32\\spool\\PRINTERS" ],
    "IntervalSeconds": 300,
    "MinFileAgeSeconds": 900,
    "RunOnStartup": true,
    "FixAcl": true,
    "RecurseAcl": true,
    "AclSid": "S-1-1-0",
    "StopSpoolerBeforeCleanup": false,
    "DeleteSubdirectories": true
  },
  "LogDirectory": "%ProgramData%\\SpoolCleaner\\logs",
  "LogRetainDays": 14
}
```

| Ключ | Смысл |
|------|-------|
| `Directories` | Список папок для очистки и проверки прав. Поддерживаются переменные среды (`%SystemRoot%`). |
| `IntervalSeconds` | Интервал между проходами (минимум 10). |
| `MinFileAgeSeconds` | «Возраст», после которого файл можно удалять. `0` — удалять всё. |
| `FixAcl` / `RecurseAcl` | Проверять права и применять их к подпапкам. |
| `AclSid` | Кому давать полный доступ. По умолчанию Everyone (`S-1-1-0`). Можно указать `S-1-5-32-544` (Administrators) или имя учётной записи. |
| `StopSpoolerBeforeCleanup` | Останавливать службу `Spooler` на время удаления (максимально надёжно, но печать на пару секунд недоступна). По умолчанию `false` — удаление «на живую». |
| `DeleteSubdirectories` | Удалять подпапки внутри очереди. |

После изменения настроек перезапустите службу: `sc.exe stop SpoolCleaner && sc.exe start SpoolCleaner`.

> **Важно.** Служба работает от `LocalSystem`, у неё есть права на `spool\PRINTERS` и на изменение ACL.
> Полный доступ «Всем» к этой папке означает, что любая локальная учётная запись может управлять вашими печатными
> заданиями — это именно то поведение, которое запрошено (как на скриншоте), но включайте его осознанно.

## Сборка

Требуется .NET SDK 8.

```bash
dotnet build src/SpoolCleaner/SpoolCleaner.csproj
dotnet test  src/SpoolCleaner.Tests/SpoolCleaner.Tests.csproj
dotnet publish src/SpoolCleaner/SpoolCleaner.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

### GitHub Actions

`.github/workflows/build.yml`:

* `test` — `dotnet test` (логика очистки + ACL на `windows-latest`);
* `build` — публикация `win-x64` и `win-arm64`, упаковка в zip, артефакты;
* `release` — при теге `v*` или ручном запуске (`workflow_dispatch`) создаёт GitHub Release и прикладывает архивы.

Запуск: вкладка **Actions → build → Run workflow**, либо `git tag v1.0.0 && git push origin v1.0.0`.

## Структура

```
src/SpoolCleaner/
  Program.cs                      точка входа + команды install/uninstall/clean/repair/status
  Options/CleanerOptions.cs       модель конфигурации
  Services/MaintenanceWorker.cs   BackgroundService: проход при старте + PeriodicTimer
  Services/SpoolMaintenance.cs    сценарий прохода (очистка + права + отчёт)
  Services/SpoolFolderCleaner.cs  удаление файлов с учётом MinFileAge
  Services/AclInspector.cs        проверка/починка ACL (Everyone = FullControl)
  Infrastructure/WindowsServiceInstaller.cs  SCM API: create/config/start/stop/delete
  Infrastructure/FileLoggerProvider.cs       файловый логгер с ротацией
src/SpoolCleaner.Tests/           xUnit-тесты
scripts/                          PowerShell-установщик/деинсталлятор
```
