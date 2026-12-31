# Установка ChaosLens для Codex и других агентов

## Если пользователь просит установить или обновить программу

Используй [готовый установщик 2.0.3](https://github.com/psiu7217/ChaosLens/releases/download/v2.0.3/ChaosLens-Setup.exe) для Windows x64, начиная с Windows 10 версии 2004 (сборка 19041). Установка выполняется для текущего пользователя. .NET входит в поставку. Для обычной установки не нужны Git, SDK, Python, ключи или авторизация в игре. Установщик без цифровой подписи. Оставь защитные настройки Windows без изменений.

**Переход с первой версии.** До 1.5.0 встроенной проверки нет. Сначала определи путь и версию запущенной копии. Закрой старую ChaosLens через значок в трее → «Выход» и дождись завершения процесса. Если меню доступно только пользователю, попроси его выйти из ChaosLens, затем продолжи. Удалять переносную папку, настройки или кэш не нужно. После установки запускай экземпляр из меню «Пуск». Проверь, что остался один процесс из `%LOCALAPPDATA%\Programs\ChaosLens`.

**Вручную** достаточно открыть `ChaosLens-Setup.exe`. Он установит приложение, добавит ярлык в «Пуск» и запустит ChaosLens в трее. Автозагрузка при входе в Windows выключена.

**Через PowerShell** используй сценарий ниже. Ключ `/S` с заглавной S отключает интерфейс и автоматический запуск, поэтому сценарий запускает приложение отдельной командой. При повторном запуске проверь путь и версию уже работающего экземпляра. Для обновления старую копию нужно закрыть через меню в трее. Сохрани пользовательские настройки.

```powershell
$ErrorActionPreference = 'Stop'
if (![Environment]::Is64BitOperatingSystem -or [Environment]::OSVersion.Version.Build -lt 19041) {
    throw 'Windows 10 2004 or later (x64) is required.'
}
$root = Join-Path $env:LOCALAPPDATA 'Programs\ChaosLens'
$exe = Join-Path $root 'ChaosLens.exe'
$status = Join-Path $env:LOCALAPPDATA 'ChaosLens\status.txt'
$minimum = [version]'2.0.3.0'
$running = @(Get-Process -Name ChaosLens -ErrorAction SilentlyContinue)
if ($running) {
    $running | Select-Object Id, Path, @{Name='Version'; Expression={$_.MainModule.FileVersionInfo.ProductVersion}}
    if ($running.Count -ne 1 -or $running[0].Path -ne $exe -or (Get-Item -LiteralPath $exe).VersionInfo.FileVersionRaw -lt $minimum) {
        throw 'Exit the old ChaosLens from the tray, wait for the process to exit and rerun.'
    }
} else {
    $version = if (Test-Path -LiteralPath $exe) { (Get-Item -LiteralPath $exe).VersionInfo.FileVersionRaw }
    if (!$version -or $version -lt $minimum -or !(Test-Path -LiteralPath "$root\market.zip")) {
        $url = 'https://github.com/psiu7217/ChaosLens/releases/download/v2.0.3/ChaosLens-Setup.exe'
        $setup = Join-Path $env:TEMP ("ChaosLens-Setup-" + [guid]::NewGuid() + ".exe")
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $setup
        $result = Start-Process -FilePath $setup -ArgumentList '/S' -Wait -PassThru -WindowStyle Hidden
        if ($result.ExitCode -ne 0) { throw "Setup failed ($($result.ExitCode))" }
        Remove-Item -LiteralPath $setup
    }
    if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath "$root\market.zip")) {
        throw 'Installation incomplete'
    }
    if ((Get-Item -LiteralPath $exe).VersionInfo.FileVersionRaw -lt $minimum) { throw 'Installed version is too old' }
    $start = Get-Date
    $app = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru -WindowStyle Hidden
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 500
        if ($app.HasExited) { throw 'ChaosLens exited during startup' }
        if ((Test-Path -LiteralPath $status) -and (Get-Item -LiteralPath $status).LastWriteTime -ge $start) { break }
    }
    if ($i -eq 60) { throw 'No fresh status from ChaosLens' }
    $active = @(Get-Process -Name ChaosLens)
    if ($active.Count -ne 1 -or $active[0].Id -ne $app.Id -or $active[0].Path -ne $exe) { throw 'Check running copies' }
    $active | Select-Object Id, Path, @{Name='Version'; Expression={$_.MainModule.FileVersionInfo.ProductVersion}}
}
Get-Content -LiteralPath $status
```

## Обновление

С версии 1.5.0 приложение проверяет GitHub при запуске и каждые 12 часов. Для ручной проверки в 1.5.0 и 1.6.0 используй меню трея. С версии 1.6.1 нажми **↻** слева от булавки на карточке. Проверка покажет результат под заголовком. Если пользователь просил обновить приложение и программа предлагает новый выпуск, нажми **«Обновить»**. Программа проверит установщик и перезапустится. В офлайн-режиме запроса к GitHub нет. Настройку сети сохраняй.

## Как проверить результат

- Проверь путь процесса и время записи `status.txt`. Файл может остаться от предыдущего запуска. Если запущена переносная версия, сообщи её путь. Не выдавай её за новую установку.
- `waiting` означает, что приложение ждёт активного окна PoE 2. При закрытой игре этого достаточно. Открывать игру для проверки не требуется.
- `F3 ready` и `Shift+F3 ready` означают, что сочетания зарегистрированы. При `conflict` или отсутствии второго сочетания в активной игре предложи выбрать другую клавишу через значок в трее. Учитывай переназначения.
- При повторном F3 в пределах минуты статус `trade-cache` означает, что использован результат завершённого поиска. Первый ответ с Trade обозначается `trade`. Ошибки сети в этот кэш не попадают. Для повторного запроса по открытой вещи используй «Обновить цену» в строке кэша. В офлайн-режиме кнопка отключена. Верхняя кнопка ↻ проверяет версию программы.
- Расскажи, как пользоваться программой. В оконном режиме или окне без рамки наведи курсор на предмет и нажми **F3**. Для сравнения видимых рунотворческих наград нажми **Shift+F3**. Для этого нужен язык распознавания Windows OCR. Оба варианта расположения значков поддерживаются. Золотая метка с ≈ показывает приблизительный ориентир. Для продолжения оставь две разные соседние награды видимыми, прокрути список и снова нажми Shift+F3 в течение двух минут. Кнопка «Сбросить» очищает объединённый список. Цены готовых камней, включая камни поддержки, появляются по мере проверки Trade 2 и хранятся 30 минут. Уровень учитывается, когда он указан. Для груды веризия с неизвестным количеством показывается цена за единицу. Не отправляй нажатия в игру для проверки.
- Для проверки интерфейса без игры выбери в трее «Пример карточки». Нажми «Лоты», чтобы увидеть демонстрационную таблицу. В строке «У вас» отображаются свойства оцениваемой вещи. Перемещение за верхнюю полосу сохраняется в настройках. Кнопка с булавкой отключает автоматическое скрытие на время сеанса.
- Сборка ориентирована на торговую лигу **Conquerors of Wraeclast**. Цена является оценкой. Статус горячей клавиши не подтверждает доступ к Trade 2.

Удаление по запросу пользователя через «Параметры» → «Приложения» → ChaosLens. Личные настройки, кэш и история в `%LOCALAPPDATA%\ChaosLens` сохраняются отдельно от приложения.

## Если пользователь просит собрать из исходников

Понадобятся Windows x64, .NET SDK 10 и доступ к NuGet для первого восстановления. Команды выполняй из корня репозитория в PowerShell. Тесты запускаются без игры. Готовые словари и модель лежат в `data`.

```powershell
# Проверка без сборки дистрибутива
dotnet run --project tests -c Release

# В tests/waystone-ru.txt есть пример волшебного путевого камня T15.
# Локальные тесты сверяют фильтры с примером и имитируют ответы Trade 2.
# Проверка отрисовки, подсказок, прокрутки и кнопок без игры
dotnet run --project tests -c Release -- --cards "$env:TEMP\ChaosLens-preview"

# Необязательно, скачивает и проверяет установщик последнего релиза без запуска
dotnet run --project tests -c Release -- --verify-release

# Переносная сборка, включает тесты
.\build.ps1 -Portable

# Локальная проверка отрисовки карточки без запросов к Trade 2
$preview = Join-Path $env:TEMP 'ChaosLens-greatsword.png'
& .\artifacts\win-x64\ChaosLens.exe --preview .\tests\greatsword-ru.txt $preview | Out-Null
if ($LASTEXITCODE -ne 0 -or !(Test-Path $preview)) { throw 'Preview failed' }

# Только для подготовки установщика, нужен NSIS 3.13 с makensis.exe в PATH
makensis.exe /INPUTCHARSET UTF8 .\tools\setup.nsi
```

Установщик появится в `artifacts\ChaosLens-Setup.exe`. Для сборки под установленный .NET Desktop Runtime 10 x64 используй `.\build.ps1` без флага. Она пишет в `Play`. Перед пересборкой закрой только копию из папки назначения. Оставь `market.zip` рядом с `ChaosLens.exe`.

При публикации исключи настройки, кэш, личные снимки и сборки из Git. В GitHub Releases загружай установщик под именем `ChaosLens-Setup.exe`, чтобы ссылка на последнюю версию оставалась рабочей.
