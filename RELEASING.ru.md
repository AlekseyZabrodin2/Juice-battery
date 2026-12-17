# Выпуск релиза Juice

Установщик — `Juice-win-Setup.exe`. Автообновление читает релизы из GitHub:
`https://github.com/AlekseyZabrodin2/Juice-battery/releases`.

Номер версии каждый раз должен быть больше предыдущего релиза. Например, после `1.0.1` следующая — `1.0.2`.

## Один раз на машине сборки

### 1. Установить CLI Velopack (`vpk`)

Обычная команда `dotnet tool install` может упасть с `401 Unauthorized`: в NuGet подключены корпоративные источники `gitlab.adani.by`, которые требуют логин. Поэтому используем отдельный конфиг только с nuget.org.

Создай файл `C:\Temp\nuget-tools.config`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
```

Установка и проверка:

```powershell
dotnet tool install -g vpk --configfile C:\Temp\nuget-tools.config
vpk --help
```

В списке команд должна быть `pack`. Обновить CLI позже:

```powershell
dotnet tool update -g vpk --configfile C:\Temp\nuget-tools.config
```

### 2. Не удалять `artifacts\releases`

В папке `D:\Develop\Juice\artifacts\releases` лежат пакеты прошлых версий. По ним `vpk` собирает дельту, которую скачивают клиенты. Если папку удалить, клиент будет скачивать полный пакет (около 80 МБ). Папка игнорируется git, хранится только локально.

## Перед каждой новой версией

### 1. Поднять номер версии

В `Juice.UI.Wpf\Juice.UI.Wpf.csproj` поставить тот же номер:

```xml
<Version>1.0.2</Version>
```

Скрипт всё равно передаёт версию через `-p:Version`, но локальные сборки и вкладка «О программе» тогда показывают правильный номер.

### 2. Закоммитить и запушить в `main`

Тег релиза ставится на текущий `main`. Код на GitHub должен уже содержать эту версию.

### 3. Закрыть запущенный Juice

Если Juice запущен из Visual Studio или с ярлыка, он держит файлы в `bin`, и `dotnet publish` может не скопировать DLL. Закрой его перед сборкой.

## Сборка

Из корня репозитория:

```powershell
cd D:\Develop\Juice
.\scripts\publish-release.ps1 -Version 1.0.2
```

Если PowerShell запрещает запуск скриптов, один раз выполни:

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

Скрипт делает две вещи:

1. `dotnet publish` собирает самодостаточное приложение `win-x64` в `artifacts\publish`.
2. `vpk pack` создаёт установщик и пакеты в `artifacts\releases`.

В логе должно быть:

- `Verified VelopackApp.Run() in 'System.Void Juice.UI.Wpf.Program::Main'`;
- нет строки `defaulting to x86`;
- предупреждение `No signing parameters provided` — нормально, подпись пока не используется.

В конце скрипт выводит список файлов. Там будут старые пакеты (`Juice-1.0.0-full.nupkg`, `Juice-1.0.1-full.nupkg`), новые (`Juice-1.0.2-full.nupkg` и дельта `Juice-1.0.1-1.0.2-delta.nupkg`), а также `Juice-win-Setup.exe`, `Juice-win-Portable.zip`, `releases.win.json`, `RELEASES`, `assets.win.json`.

`Juice-win-Setup.exe` и `Juice-win-Portable.zip` всегда соответствуют последней собранной версии.

## Релиз на GitHub

1. Открой https://github.com/AlekseyZabrodin2/Juice-battery/releases и нажми **Draft a new release**.
2. **Choose a tag:** `v1.0.2`, создать новый тег. **Target:** `main`.
3. **Release title:** `Juice 1.0.2`.
4. **Description:** что изменилось по сравнению с прошлой версией.
5. **Attach binaries:** перетащи **все** файлы из `D:\Develop\Juice\artifacts\releases`, включая пакеты `1.0.0` и `1.0.1`. Имена не меняй: клиент ищет пакеты по `releases.win.json`.
6. **Set as a pre-release:** выключено. **Set as the latest release:** включено.
7. Сначала нажми **Save draft** и проверь установку `Juice-win-Setup.exe` на другой машине. Черновик клиенты не видят, автообновление его не использует.
8. Когда всё проверено, нажми **Publish release**.

Предыдущие релизы не удалять и не снимать с публикации.

## Проверка после публикации

На машине с предыдущей версией:

1. Запусти Juice и подожди около 10 секунд. Либо открой **Настройки → О программе → Проверить обновления**. Автопроверка должна быть включена.
2. Должно появиться предложение скачать новую версию. Нажми **Скачать и перезапустить**.
3. После перезапуска во вкладке «О программе» должен быть новый номер, а настройки и список устройств должны остаться.

## Клиентам

- Отправляй ссылку на страницу последнего релиза, а не файл в мессенджере.
- Для установки нужен `Juice-win-Setup.exe`. Windows может показать SmartScreen, потому что файл не подписан: **Подробнее → Всё равно выполнить**.
- `Juice-win-Portable.zip` — вариант без установки. Автообновление у него не работает.

## Удаление

Программа появляется в **Параметры → Приложения → Установленные приложения**. Если пункта нет, удаление вручную:

```powershell
& "$env:LOCALAPPDATA\Juice\Update.exe" --uninstall
```

Настройки в `%LocalAppData%\Juice\` (`settings.json`, `devices.json`, `logs`) эта команда не трогает.

## Чего не делать

- Не включать `PublishSingleFile`: один большой exe ломает маленькие дельта-обновления.
- Не удалять `artifacts\releases` перед сборкой.
- Не публиковать ту же или меньшую версию: клиент обновляется только на номер выше текущего.
- Не переименовывать файлы в релизе.
