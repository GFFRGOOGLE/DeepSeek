# DeepSeek для Windows

Неофициальный настольный клиент чата [DeepSeek](https://chat.deepseek.com/) для Windows 10/11.
Сделан на WPF и WebView2, распространяется с открытым исходным кодом по лицензии MIT.

Сайт проекта: https://gffrgoogle.github.io/DeepSeek/

## Возможности

- Отдельное окно приложения с меню «Приложение / Редактировать / Вид».
- Тёмная, светлая и системная темы; выбор языка сайта; масштаб страницы.
- Одно окно приложения (защита от случайного запуска копий).
- Автозапуск при входе в Windows.
- Режим производительности и автоматическое сворачивание рассуждений.
- Экспорт текущего чата и выборочный экспорт нескольких чатов в Markdown.
- Папка «Дипсик чаты» в «Документах» для экспорта.
- Открытие текущего чата в браузере по умолчанию.
- Проверка обновлений из GitHub Releases, скачивание MSI и установка из приложения.
- Встроенная панель разработчика: консоль, журнал, данные настроек.

## Скачать

Готовые сборки: [GitHub Releases](https://github.com/GFFRGOOGLE/DeepSeek/releases/latest).

- `DeepSeek-Setup-1.0.0.msi` — установщик для текущего пользователя (без прав администратора).
- `DeepSeek.exe` — портативная версия.

Требования: Windows 10/11 x64, Microsoft Edge WebView2 Runtime (обычно уже установлен).

## Обновления

В приложении: **«Приложение → Проверить обновления…»**.
Автопроверка выполняется при запуске не чаще раза в 24 часа.

Репозиторий обновлений: `GFFRGOOGLE/DeepSeek` — задаётся в
**«Настройки → Репозиторий обновлений GitHub»**.
Чтобы вышло обновление, тег релиза на GitHub должен быть выше текущей версии (`1.0.0`).

## Сборка

Нужны .NET 8 SDK, WiX 5.0.2 (`dotnet tool install --global wix`) и WebView2 Runtime.

```powershell
cd DeepSeekDesktop
dotnet publish -c Release -o dist

cd ..\installer
wix build Product.wxs -ext WixToolset.UI.wixext -o DeepSeek-Setup-1.0.0.msi -culture ru-RU
```

## Структура

- `DeepSeekDesktop/` — исходники приложения (WPF, WebView2).
- `installer/` — исходник MSI (WiX).
- `website/` — статический сайт проекта для GitHub Pages.
- `release/` — локальная папка сборки (не коммитится).

## Данные приложения

- Настройки и профиль: `%LOCALAPPDATA%\DeepSeekDesktop`
- Журнал: `%LOCALAPPDATA%\DeepSeekDesktop\logs\app.log`
- Скачанные обновления: `%LOCALAPPDATA%\DeepSeekDesktop\Updates`

## Лицензия

MIT. Проект не связан с DeepSeek и не является официальным клиентом.
