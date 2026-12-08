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

1. Скачайте установщик из [Releases](https://github.com/zigorminsk-debug/spool-cleaner/releases/latest):
   * `SpoolCleaner-Setup-win-x64.exe` — обычные ПК и серверы (x64);
   * `SpoolCleaner-Setup-win-arm64.exe` — Windows on ARM.
2. Запустите его двойным щелчком. Мастер сам:
   * скопирует файлы в `C:\Program Files\Spool Cleaner`;
   * зарегистрирует службу `SpoolCleaner` (автозапуск с системой, `LocalSystem`) **и сразу запустит её**;
   * добавит ярлыки «Папка с журналом» и «Удалить Spool Cleaner» в меню «Пуск»;
   * появится в «Установка и удаление программ» — удаление одной кнопкой, вместе со службой.

   UAC попросит подтверждение — это нормально, установка службы требует прав администратора.

3. Проверить, что служба поднялась:

```powershell
Get-Service SpoolCleaner      # Status: Running, StartType: Automatic
```

Тихая установка (для развёртывания / GPO):

```cmd
SpoolCleaner-Setup-win-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

Сборка установщика локально (нужен [Inno Setup 6](https://jrsoftware.org/isdl.php)):

```cmd
dotnet publish src\SpoolCleaner\SpoolCleaner.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:AssemblyName=spoolcleaner ^
  -o publish\win-x64
iscc installer\SpoolCleaner.iss
```

`setup.exe` появится в `dist\`.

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

После изменения настроек перезапустите службу:

```powershell
Restart-Service SpoolCleaner
```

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

1. **test** — `dotnet test` (логика очистки и ACL) на `windows-latest`;
2. **installer** — публикация self-contained `spoolcleaner.exe`, затем Inno Setup собирает `setup.exe`
   для `win-x64` и `win-arm64`, после чего CI **реально прогоняет установку**: тихая установка → проверка,
   что служба `RUNNING` с `AUTO_START` и `LocalSystem` → проверка ACL (`Everyone:(OI)(CI)(F)`) →
   тихое удаление → проверка, что служба исчезла. Логи падения публикуются отдельным check run
   `smoke-diagnostics`;
3. **release** — по тегу `v*` или ручному запуску (`workflow_dispatch`) создаёт GitHub Release
   с двумя `setup.exe`.

Запуск: вкладка **Actions → build → Run workflow**, либо `git tag v1.0.3 && git push origin v1.0.3`.

## Структура

```
src/SpoolCleaner/
  Program.cs                      точка входа + команды install/uninstall/start/stop/clean/repair/status
  Options/CleanerOptions.cs       модель конфигурации
  Services/MaintenanceWorker.cs   BackgroundService: проход при старте + PeriodicTimer
  Services/SpoolMaintenance.cs    сценарий прохода (очистка + права + отчёт)
  Services/SpoolFolderCleaner.cs  удаление файлов с учётом MinFileAge
  Services/AclInspector.cs        проверка/починка ACL (Everyone = FullControl)
  Infrastructure/WindowsServiceInstaller.cs  SCM API: create/config/start/stop/delete
  Infrastructure/FileLoggerProvider.cs       файловый логгер с ротацией
src/SpoolCleaner.Tests/           xUnit-тесты
installer/                        Inno Setup (setup.exe) + smoke-test.ps1 для CI
```
