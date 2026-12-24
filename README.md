# Myonic

Кроссплатформенный дневник силовых тренировок и прогрессии на `.NET 10 MAUI` с локальным хранением данных в `SQLite`.

## Основные возможности

- **Профиль и старт:** одноразовый экран приветствия с вводом имени и минималистичный профиль атлета (вес берётся из истории замеров тела).
- **Программы и расписание:** конструктор тренировочных программ, сворачиваемые карточки (аккордеон), выбор основной программы для расписания.
- **Техасский метод:** встроенный 12-недельный циклический шаблон с опциональным блоком пикирования на 3 недели, переключением недель и авторасчётом весов (округление до 2,5 кг).
- **Тренировка и история:** ведение активной тренировки, учёт подходов и весов, таймер отдыха, просмотр истории сессий.
- **Прогресс и аналитика:** замеры тела, силовые цели, зал славы (PR), расчёт 1ПМ и графики прогресса.
- **ИИ-аналитика (опционально):** разбор тренировки, упражнения, периода и общего прогресса, структурирование заметок, нативное отображение Markdown. Поддерживаются Google Gemini, Anthropic, OpenAI, DeepSeek, Qwen, OpenRouter, локальные серверы Ollama и LM Studio, а также совместимые API.
- **Уведомления:** локальные напоминания о тренировках (при первом запуске выключены по умолчанию).
- **Резервное копирование:** экспорт и импорт данных в форматах JSON и SQLite.

## Структура решения

- `Myonic.Core` - доменные модели, формулы прогрессии, Техасский метод, промпты и парсер Markdown.
- `Myonic.Data` - работа с SQLite (`sqlite-net-pcl`), миграции, репозитории, бэкапы и клиент ИИ-анализа.
- `Myonic.App` - интерфейс `.NET MAUI`, ViewModel (MVVM), уведомления и платформенная интеграция (Android, Windows, iOS, MacCatalyst).
- `Myonic.Tests` - модульные и интеграционные тесты (`xUnit`).

## Приватность и хранение данных

- Все тренировки, цели, замеры, программы и профиль хранятся локально на устройстве в базе SQLite. На Android отключён системный облачный бэкап (`android:allowBackup="false"`).
- Если настроен ИИ-анализ, запросы с данными выбранного отчёта отправляются напрямую выбранному пользователем провайдеру без промежуточных серверов. API-ключ сохраняется локально на устройстве.
- На Android открытый HTTP разрешён только для `localhost`, `127.0.0.1` и `10.0.2.2` (`Myonic.App/Platforms/Android/Resources/xml/network_security_config.xml`).

## Сборка и тесты

Версия приложения: `1.0` (`ApplicationId`: `com.myonic.app`).

### Тесты

```powershell
dotnet test Myonic.Tests\Myonic.Tests.csproj
```

### Подпись Android Release

Ключ подписи и пароли не хранятся в Git (исключены в `.gitignore`). Поддерживаются два варианта:

1. Локальный файл `android-signing.local.props` в корне репозитория (автоматически импортируется из `Myonic.App.csproj` для Android Release).
2. Переменные окружения: `ANDROID_KEYSTORE_PATH`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`, `ANDROID_STORE_PASSWORD`.

> Важно: сохраните резервную копию `signing/myonic-release.keystore` и `android-signing.local.props` вне репозитория. Без этого ключа последующие версии APK нельзя будет установить поверх существующего приложения.

### Android Release (APK)

```powershell
dotnet publish Myonic.App\Myonic.App.csproj -f net10.0-android -c Release -p:AndroidPackageFormat=apk -o ReleaseBuilds\Android
```

Для сборки пакета под Google Play (AAB) замените `-p:AndroidPackageFormat=apk` на `-p:AndroidPackageFormat=aab`.

### Windows Release

```powershell
dotnet publish Myonic.App\Myonic.App.csproj -f net10.0-windows10.0.19041.0 -c Release -o ReleaseBuilds\Windows
```

Текущий режим Windows-сборки: `<WindowsPackageType>None</WindowsPackageType>` (распакованное приложение).

## Лицензия

Проект распространяется по лицензии [PolyForm Noncommercial License 1.0.0](LICENSE) (`https://polyformproject.org/licenses/noncommercial/1.0.0`).

Код можно копировать, изучать, изменять и распространять для любых некоммерческих целей при условии сохранения текста или ссылки на лицензию и строки уведомления из файла [NOTICE](NOTICE):

`Required Notice: Copyright 2026 Aziz Mirzakamilov (https://github.com/AbdulazizMirzakamilov/Myonic)`

Коммерческое использование без отдельного разрешения автора не допускается.
