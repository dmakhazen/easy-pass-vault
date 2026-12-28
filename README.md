# easy-pass-vault

![What Easy Pass Vault can do](docs/images/overview-en.png)

[English](#english) · [Русский](#русский)

## English

A free vault for passwords and texts on Windows x64. Everything lies in one encrypted file on your computer. No account, no cloud. The vault works without the internet; what the program uses the internet for is written [below](#what-the-program-uses-the-internet-for).

> **This page describes version 1.62**, the [latest release](https://github.com/dmakhazen/easy-pass-vault/releases/latest). If you used version 0.27 or older, make a copy of your vault before you open it in 1.62.

### What it can do

- **Entries and texts.** Usernames, passwords, websites and notes; text files with headings; folders with colors and icons.
- **Attachments.** Pictures, documents and other files inside the vault. Pictures and texts can be viewed without saving them to the disk.
- **One-time codes** for signing in, as in Google Authenticator, and import from it.
- **History.** Former passwords and texts can be seen, compared and restored.
- **Trash.** A deleted entry or file can be restored for 30 days. One-time codes do not go to the trash.
- **Search** in all folders and in old versions.
- **Password generator** and **expiry dates**.
- **Hints about the master password** when you create a vault: how strong it is and how long it would take to guess it.
- **A short introduction** when a vault is opened for the first time on a computer: how it is saved, where to turn on a copy in the cloud, where the file can be kept.
- **Safe save.** The new file is checked before it takes the place of the old one. In the format v2 every save makes a new file with the version in its name, and previous copies stay next to it.
- **Closing by itself** when you do not use the program.
- **10 languages, 16 themes, 21 fonts.**

### Install

1. Download `easy-pass-vault-win-x64.zip` from the [latest release](https://github.com/dmakhazen/easy-pass-vault/releases/latest). The other files there are for updates, you do not need them.
2. Extract the whole archive into a folder where you can write files, for example in Documents.
3. Run `easy-pass-vault.exe`. Nothing is installed into Windows.
4. Choose the language on the start screen. The first start is in English.
5. Press **Create vault**, choose the folder and the name, then a master password. Documents and `Personal` are filled in already. The program tells how strong it is; 12 characters or more are better.

**A forgotten master password cannot be recovered.** Nobody has a second key, the author neither.

#### The warning of Windows at the first start

Windows may show **Windows protected your PC**. The reason: the program has no paid certificate of a publisher, and few people have downloaded it so far. It does not mean that a virus was found.

1. Check that you downloaded the archive from `github.com/dmakhazen/easy-pass-vault`. If it came from another place, do not run it.
2. Press **More info**, then **Run anyway**.

If **Smart App Control** is on in Windows 11, Windows may block the program completely. Do not turn this protection off for the sake of one program.

### If you used version 0.27 or older

Version 1.62 has a new format of the vault, **v2**. History, the trash, one-time codes, expiry dates, vault versions, previous copies and folder colors need it.

```mermaid
flowchart TB
    A["Open the old file"] --> B{"Update format?"}
    B -->|"Not now"| C["Works as before,<br/>new features are off"]
    B -->|"Update format"| D["Old file is copied"]
    D --> E["Vault is saved in v2"]
```

- **In the old format every save replaces the file and leaves no previous copy.** If you press **Not now**, make copies yourself.
- The program asks when you first open the file. It may ask again if you have not opened the file for a long time. You can also press **Update format** in the header later.
- **The old file stays next to the vault**: `{name}_format-v1.kdbx`. The program never deletes it. It opens with the same master password and holds the old passwords.
- **Do not edit a v2 file in version 0.27 or older.** It opens there, but former versions of texts may be lost. For the old program make a copy of `{name}_format-v1.kdbx` and open that copy: version 0.27 saves into the file you opened. If you open `_format-v1` in 1.62, your edits go to a new file, `{name}_format-v1_edited.kdbx`.
- If the vault was made by a program newer than yours, it opens for viewing only and is not changed.

### How to use it

| I want to | How |
|---|---|
| Save | **Save** or **Ctrl+S**. Until then the file on the disk does not change |
| See what is not saved | The line **Unsaved changes: N** under the name of the vault |
| Undo typing | **Ctrl+Z**, in the field you are editing |
| Find something | The field above the list or **Ctrl+F**. **Enter** goes to the next match |
| Copy a password | **Copy** next to it. The clipboard is not cleared by itself |
| Make a password | **Generator** in the header |
| Bring back an old password | **History** above the entry, then **Restore this version** |
| See all changes | The version label next to the name of the vault, for example **v.12** |
| Bring back a deleted entry | **Trash** under the folders, then **Restore** |
| Color a folder | Right-click the folder |
| Set a date | **Valid until** in an entry, **Date** above a text |
| Change the language, theme or font | The gear, then **Language and appearance** |
| See what takes up space | **Settings**, **Vault size** |

#### One-time codes

The section **Authenticator (OTP)** is above the folders. Click a code to copy it.

- **One code:** press **+ Add** and type the key from the website, or paste a screenshot of the QR code with **Ctrl+V**.
- **All codes from Google Authenticator:** press **Import** and show the QR code from the phone to the camera. A picture, a text or an `otp.json` file works too. **Do not remove the codes from the phone** until you have checked that they work here.
- Only codes by time (TOTP) are supported.
- If the password and the code of one website lie in one vault, both are protected by one master password. For the strictest protection keep the codes on another device.

#### Trash and history

- A deleted entry or file stays in the trash for 30 days. The settings also have 7 days, 90 days and no trash.
- What is overdue is erased together with your next save, not by itself.
- Ten former versions of every entry and text are kept. The settings change the number or turn the history off.
- **Previous copies of the vault are separate files.** They keep the old passwords even after you deleted the history.

#### Where the copies are

- **The vault itself** has its version in the file name. Every save makes a new file: after `{name}_v12.kdbx` comes `{name}_v13.kdbx`, and the program goes on with the new one. A shortcut on the desktop still leads to the old file, so open the vault from the start screen of the program. This is only in the format v2. To turn it off: **Settings**, **Saving**, **Version in the file name**. Then every save writes into the same file.
- **Previous copies** lie next to the vault: `{name}_v12.kdbx`. By default there are three. They are made only in the format v2 and only while **Version in the file name** is on. Turning it off does not delete the copies already made.
- **A copy on another disk**, a USB drive or a network folder is off by default. Turn it on in **Settings**, **Copy**.
- If the main file does not open but a previous copy or the file `_format-v1` opens with the same password, the program offers it.

#### Closing by itself

**Settings**, **Security**: 15 minutes, 1, 8 or 24 hours. It is off by default. The program warns 30 seconds before. If there are unsaved changes or an unfinished form, the vault is hidden, not closed: enter the master password and go on. What is not saved is only in memory, so closing the program loses it.

### What the program uses the internet for

| When | Where | What for |
|---|---|---|
| At every start | `github.com`, `*.githubusercontent.com` | Asks for the number of the latest version; if there is a newer one, reads what is new in it. **Settings**, **Updates** turns this off |
| You click the version in the menu | `github.com`, `*.githubusercontent.com` | The same check. It works even if the check at the start is off |
| You press **Update** | `github.com`, `*.githubusercontent.com` | Downloads the new version |
| You press **Download … MB** in the import of codes | `api.nuget.org` | Downloads a library for the camera, if the ordinary way did not work |

- The program sends nothing about you, your computer or your vault. The website sees your IP address, as any website does.
- The program sends the vault, the passwords and the pictures from the camera nowhere. The only exception is your own choice: if you turn on a copy in a network folder, the encrypted file is written there.
- Links to websites open in your browser, only when you click them.

### Limits you should know

- A vault file may be at most 512 MB. Above about 100 MB opening and saving take noticeable time.
- **Export text** writes all passwords into an ordinary file without encryption. Delete it after use. It is not a full copy: the files of attachments, the keys of one-time codes, the trash and the history are not in it.
- The settings file `easy-pass-vault.window.json` lies next to the program. It has the paths of your vaults, but no passwords and no titles.
- The program has had no independent security audit.
- The file has the KDBX 4 format, but opening it in the KeePass program itself has not been checked.

### How encryption works

```mermaid
flowchart TB
    P["Master password<br/>+ random salt"] --> K["Argon2id makes the key"]
    D["Entries, texts,<br/>attachments"] --> E["KeePassLib encrypts"]
    K --> E
    E --> T["New file"]
    T --> C["Read back and compared"]
    C --> F["Takes the place<br/>of the old file"]
```

New vaults use AES-256 and HMAC in the KDBX 4 format, with Argon2id. The program has no encryption of its own: this part is done by [KeePassLib](https://github.com/werdes/KeePassLib.Standard). History, the trash and one-time codes lie inside the same encrypted file. Uncompressed KDBX 4 files with Argon2id are supported. A file made in another program may not open if it has other settings. [KDBX 4 specification](https://keepass.info/help/kb/kdbx.html).

### Android viewer

`src/EasyPassVault.Android` is a viewer of the same files for Android 8 and newer. It shows, searches and copies, but cannot change the vault. It asks for no permissions and has no access to the network. One-time codes are not shown there yet. It was not built and tried for version 1.62. It is not in the releases: build it with `./scripts/Build-Apk.ps1`, which needs the `android` workload, a JDK in `.tools/android/jdk` and the Android SDK in `.tools/android/sdk`.

### Build and test

Use the .NET SDK specified in `global.json`. Run these PowerShell commands from the project root:

```powershell
. ./scripts/Environment.ps1
& $dotnetExe restore src/EasyPassVault.App/EasyPassVault.App.csproj --configfile NuGet.Config
& $dotnetExe restore tests/EasyPassVault.Tests/EasyPassVault.Tests.csproj --configfile NuGet.Config
& $dotnetExe restore tests/EasyPassVault.UiTests/EasyPassVault.UiTests.csproj --configfile NuGet.Config
& $dotnetExe restore tests/EasyPassVault.FileTests/EasyPassVault.FileTests.csproj --configfile NuGet.Config
./scripts/Test.ps1
./scripts/Publish.ps1
```

The program is written to `.artifacts/portable/win-x64`.

### How versions are released

- **1.62** is the first version that can update itself. Install it by hand: 0.27 and older cannot update themselves.
- **From 1.62 on**, versions are built, tested and signed on the computer of the author with `scripts/Release.ps1`. The signing key is never on GitHub. This signature is for updates only: Windows does not know it, so its warning at the first start stays.
- Before an update the program checks the signature, the size and the hash. A version without the right signature is not installed.
- If the new version does not start, the former one comes back.

The number of the version comes only from `<Version>` in `src/EasyPassVault.App/EasyPassVault.App.csproj`; the tag of a release is `v{Version}`.

### License

Copyright (C) 2026 dmakhazen

Easy Pass Vault is free software under the [GNU General Public License, version 3 or later](LICENSE), without any warranty. It gives no trademark rights to the name "Easy Pass Vault" or the logo: see [TRADEMARKS.md](TRADEMARKS.md). The licenses of the libraries are in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

**Additional permission under GNU GPL version 3 section 7.** If you modify this program, or any covered work, by linking or combining it with the Microsoft .NET runtime and Windows Presentation Foundation (or a modified version of them), containing parts covered by the terms of the Microsoft .NET Library License or the Windows SDK License, the licensors of this program grant you additional permission to convey the resulting work. This permission covers the code of Easy Pass Vault only, not KeePassLib.

Bug reports and ideas are welcome. Code from others (pull requests) is not accepted for now, so that the author can still change the license of the program later.

## Русский

![Что умеет Easy Pass Vault](docs/images/overview-ru.png)

Бесплатное хранилище паролей и текстов для Windows x64. Всё лежит в одном зашифрованном файле на вашем компьютере. Без аккаунта и облака. Хранилище работает без интернета; для чего программа выходит в сеть, написано [ниже](#для-чего-программе-интернет).

> **Эта страница описывает версию 1.62**, [последний выпуск](https://github.com/dmakhazen/easy-pass-vault/releases/latest). Если вы пользовались версией 0.27 или старше, сделайте копию хранилища, прежде чем открыть его в 1.62.

### Что умеет

- **Записи и тексты.** Логины, пароли, сайты и заметки; текстовые файлы с заголовками; папки с цветами и значками.
- **Вложения.** Картинки, документы и другие файлы внутри хранилища. Картинки и тексты можно смотреть, не сохраняя на диск.
- **Одноразовые коды** для входа, как в Google Authenticator, и импорт из него.
- **История.** Прежние пароли и тексты можно посмотреть, сравнить и восстановить.
- **Корзина.** Удалённую запись или файл можно вернуть в течение 30 дней. Одноразовые коды в корзину не попадают.
- **Поиск** по всем папкам и по старым версиям.
- **Генератор паролей** и **сроки действия**.
- **Подсказки о главном пароле** при создании хранилища: насколько он надёжен и сколько времени займёт подбор.
- **Короткое знакомство** при первом открытии хранилища на компьютере: как оно сохраняется, где включить копию в облако, где можно держать файл.
- **Безопасное сохранение.** Новый файл проверяется и только потом заменяет старый. В формате v2 каждое сохранение создаёт новый файл с номером версии в имени, а рядом остаются предыдущие копии.
- **Автоматическое закрытие**, если вы не пользуетесь программой.
- **10 языков, 16 тем, 21 шрифт.**

### Установка

1. Скачайте `easy-pass-vault-win-x64.zip` со страницы [последнего выпуска](https://github.com/dmakhazen/easy-pass-vault/releases/latest). Остальные файлы там нужны для обновлений, скачивать их не нужно.
2. Распакуйте весь архив в папку, в которую можно записывать файлы, например в «Документы».
3. Запустите `easy-pass-vault.exe`. В Windows ничего не устанавливается.
4. На стартовом экране выберите **Русский**: в первый раз программа открывается на английском.
5. Нажмите **«Создать хранилище»**, выберите папку и название, затем придумайте главный пароль. «Документы» и `Personal` уже подставлены. Программа подскажет, насколько он надёжен; лучше от 12 символов.

**Забытый главный пароль восстановить нельзя.** Второго ключа нет ни у кого, у автора тоже.

#### Предупреждение Windows при первом запуске

Windows может показать окно **«Система Windows защитила ваш компьютер»**. Причина: у программы нет платного сертификата издателя, и её пока скачало мало людей. Это не значит, что найден вирус.

1. Проверьте, что скачали архив с `github.com/dmakhazen/easy-pass-vault`. Если он из другого места, не запускайте его.
2. Нажмите **«Подробнее»**, затем **«Выполнить в любом случае»**.

Если в Windows 11 включено **«Интеллектуальное управление приложениями»** (Smart App Control), Windows может заблокировать программу совсем. Не выключайте эту защиту ради одной программы.

### Если вы пользовались версией 0.27 или старше

В версии 1.62 новый формат хранилища, **v2**. Он нужен для истории, корзины, одноразовых кодов, сроков, версий хранилища, предыдущих копий и цветов папок.

```mermaid
flowchart TB
    A["Открыть старый файл"] --> B{"Обновить формат?"}
    B -->|"Не сейчас"| C["Работает как раньше,<br/>нового нет"]
    B -->|"Обновить формат"| D["Старый файл копируется"]
    D --> E["Хранилище сохраняется в v2"]
```

- **В старом формате каждое сохранение заменяет файл, и предыдущей копии не остаётся.** Если вы нажали **«Не сейчас»**, делайте копии сами.
- Программа спросит при первом открытии файла. Если вы долго его не открывали, может спросить ещё раз. Кнопка **«Обновить формат»** есть и в шапке.
- **Старый файл остаётся рядом с хранилищем**: `{название}_format-v1.kdbx`. Программа его никогда не удаляет. Он открывается тем же главным паролем, в нём лежат прежние пароли.
- **Не изменяйте файл v2 в версии 0.27 и старше.** Он там откроется, но прежние версии текстов могут пропасть. Для старой программы скопируйте `{название}_format-v1.kdbx` и откройте копию: версия 0.27 сохраняет прямо в открытый файл. Если открыть `_format-v1` в 1.62, правки запишутся в новый файл `{название}_format-v1_edited.kdbx`.
- Если хранилище создано программой новее вашей, оно откроется только для просмотра и не изменится.

### Как пользоваться

| Что нужно | Как |
|---|---|
| Сохранить | **«Сохранить»** или **Ctrl+S**. До этого файл на диске не меняется |
| Увидеть, что не сохранено | Строка **«Не сохранено правок: N»** под названием хранилища |
| Отменить ввод | **Ctrl+Z** в том поле, которое правите |
| Найти | Поле над списком или **Ctrl+F**. **Enter** ведёт к следующему совпадению |
| Скопировать пароль | **«Копировать»** рядом с ним. Буфер обмена сам не очищается |
| Придумать пароль | **«Генератор»** в шапке |
| Вернуть старый пароль | **«История»** над записью, затем **«Восстановить»** |
| Увидеть все изменения | Метка версии рядом с названием хранилища, например **«v.12»** |
| Вернуть удалённую запись | **«Корзина»** под папками, затем **«Вернуть»** |
| Покрасить папку | Щёлкнуть по папке правой кнопкой |
| Поставить срок | **«Действует до»** в записи, **«Срок»** над текстом |
| Сменить язык, тему или шрифт | Шестерёнка, затем **«Язык и внешний вид»** |
| Узнать, что занимает место | **«Настройки»**, **«Размер хранилища»** |

#### Одноразовые коды

Раздел **«Authenticator (OTP)»** стоит над папками. Чтобы скопировать код, нажмите на него.

- **Один код:** нажмите **«+ Добавить»** и введите ключ с сайта или вставьте снимок QR-кода клавишами **Ctrl+V**.
- **Все коды из Google Authenticator:** нажмите **«Импорт»** и покажите камере QR-код с телефона. Подойдут и картинка, текст или файл `otp.json`. **Не удаляйте коды с телефона**, пока не проверите, что здесь они работают.
- Поддерживаются только коды по времени (TOTP).
- Если пароль и код одного сайта лежат в одном хранилище, оба защищены одним главным паролем. Для самой строгой защиты держите коды на другом устройстве.

#### Корзина и история

- Удалённая запись или файл лежит в корзине 30 дней. В настройках есть ещё 7 дней, 90 дней и «Нет».
- Просроченное стирается вместе с вашим следующим сохранением, а не само по себе.
- У каждой записи и текста хранится десять прежних версий. В настройках можно изменить число или выключить историю.
- **Предыдущие копии хранилища — отдельные файлы.** Старые пароли остаются в них, даже если вы удалили историю.

#### Где лежат копии

- **Само хранилище** — файл с номером версии в имени. Каждое сохранение создаёт новый файл: после `{название}_v12.kdbx` — `{название}_v13.kdbx`, и программа дальше работает с новым. Ярлык на рабочем столе по-прежнему ведёт на старый файл, поэтому открывайте хранилище со стартового экрана программы. Так только в формате v2. Выключить: **«Настройки»**, раздел **«Сохранение»**, **«Версия в имени файла»**. Тогда каждое сохранение пишет в один и тот же файл.
- **Предыдущие копии** — рядом с хранилищем: `{название}_v12.kdbx`. По умолчанию их три. Они создаются только в формате v2 и только когда включена **«Версия в имени файла»**. Если её выключить, уже созданные копии не удаляются.
- **Копия на другой диск**, флешку или в сетевую папку по умолчанию выключена. Включить: **«Настройки»**, раздел **«Копия»**.
- Если основной файл не открывается, а предыдущая копия или файл `_format-v1` открывается тем же паролем, программа предложит его.

#### Автоматическое закрытие

**«Настройки»**, раздел **«Безопасность»**: 15 минут, 1 час, 8 или 24 часа. По умолчанию выключено. За 30 секунд программа предупредит. Если есть несохранённые правки или незаконченная форма, хранилище не закроется, а скроется: введите главный пароль и продолжайте. Несохранённое лежит только в памяти, поэтому при закрытии программы оно пропадёт.

### Для чего программе интернет

| Когда | Куда | Зачем |
|---|---|---|
| При каждом запуске | `github.com`, `*.githubusercontent.com` | Спросить номер последней версии; если есть новая — прочитать, что в ней изменилось. Отключается: **«Настройки»**, раздел **«Обновления»** |
| Вы нажали на версию в меню | `github.com`, `*.githubusercontent.com` | Та же проверка. Работает, даже если проверка при запуске выключена |
| Вы нажали **«Обновить»** | `github.com`, `*.githubusercontent.com` | Скачать новую версию |
| Вы нажали **«Скачать … МБ»** в импорте кодов | `api.nuget.org` | Скачать библиотеку для камеры, если обычный способ не сработал |

- О вас, компьютере и хранилище программа ничего не передаёт. IP-адрес сайт видит, как любой сайт.
- Хранилище, пароли и кадры с камеры программа никуда не отправляет. Исключение — ваш выбор: если включить копию в сетевую папку, туда запишется зашифрованный файл.
- Ссылки на сайты открываются в вашем браузере, только когда вы на них нажали.

### Что важно знать

- Файл хранилища — не больше 512 МБ. После 100 МБ открытие и сохранение занимают заметное время.
- **«Экспорт в текст»** записывает все пароли в обычный файл без шифрования. Удалите его, когда он больше не нужен. Это не полная копия: в ней нет самих вложений, ключей одноразовых кодов, корзины и истории.
- Рядом с программой лежит файл настроек `easy-pass-vault.window.json`. В нём пути к вашим хранилищам, но нет паролей и названий записей.
- Независимой проверки безопасности программа не проходила.
- Файл имеет формат KDBX 4, но открытие в самой программе KeePass не проверялось.

### Как работает шифрование

```mermaid
flowchart TB
    P["Главный пароль<br/>+ случайная соль"] --> K["Argon2id получает ключ"]
    D["Записи, тексты,<br/>вложения"] --> E["KeePassLib шифрует"]
    K --> E
    E --> T["Новый файл"]
    T --> C["Прочитан и сверен"]
    C --> F["Заменяет старый файл"]
```

Новые хранилища используют AES-256 и HMAC в формате KDBX 4, с Argon2id. Своего шифрования в программе нет: это делает библиотека [KeePassLib](https://github.com/werdes/KeePassLib.Standard). История, корзина и одноразовые коды лежат внутри того же зашифрованного файла. Поддерживаются файлы KDBX 4 с Argon2id без сжатия. Файл из другой программы может не открыться, если у него другие настройки. [Спецификация KDBX 4](https://keepass.info/help/kb/kdbx.html).

### Просмотр на Android

`src/EasyPassVault.Android` — просмотр тех же файлов на Android 8 и новее. Приложение показывает, ищет и копирует, но изменить хранилище не может. Разрешений не просит, доступа к сети у него нет. Одноразовые коды там пока не показываются. Для версии 1.62 его не собирали и не пробовали. В релизах его нет: собирается командой `./scripts/Build-Apk.ps1`, нужны workload `android`, JDK в `.tools/android/jdk` и Android SDK в `.tools/android/sdk`.

### Сборка

Команды — в [английском разделе](#build-and-test). Готовая программа появится в `.artifacts/portable/win-x64`.

### Как выходят версии

- **1.62** — первая версия, которая умеет обновляться. Установите её вручную: 0.27 и старше сами не обновляются.
- **Начиная с 1.62** автор собирает, проверяет и подписывает версии на своём компьютере командой `scripts/Release.ps1`. Ключа подписи на GitHub нет. Эта подпись нужна только для обновлений: Windows её не знает, поэтому предупреждение при первом запуске остаётся.
- Перед обновлением программа проверяет подпись, размер и контрольную сумму. Версию без верной подписи она не установит.
- Если новая версия не запустилась, возвращается прежняя.

Номер версии задаётся только в `<Version>` файла `src/EasyPassVault.App/EasyPassVault.App.csproj`, тег релиза — `v{Version}`.

### Лицензия

Copyright (C) 2026 dmakhazen

Easy Pass Vault — свободная программа под лицензией [GNU General Public License версии 3 или более поздней](LICENSE), без каких-либо гарантий. Прав на название «Easy Pass Vault» и знак как на товарные знаки она не даёт, условия — в [TRADEMARKS.md](TRADEMARKS.md). Лицензии библиотек — в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

**Дополнительное разрешение по пункту 7 GNU GPL версии 3.** Если вы изменяете эту программу или произведение на её основе, связывая или объединяя их со средой Microsoft .NET и Windows Presentation Foundation (или их изменёнными версиями), части которых распространяются на условиях Microsoft .NET Library License или Windows SDK License, правообладатели этой программы дополнительно разрешают вам распространять полученный результат. Разрешение относится только к коду Easy Pass Vault и не относится к KeePassLib.

Сообщения об ошибках и идеи приветствуются. Чужой код (pull request) пока не принимается, чтобы автор мог позже сменить лицензию программы.
