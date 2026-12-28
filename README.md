# easy-pass-vault

[English](#english) · [Русский](#русский)

## English

![What Easy Pass Vault can do](docs/images/overview-en.png)

A free vault for passwords and texts on Windows. Everything lies in one encrypted file on your computer, without an account and a cloud.

### How to start

1. Download `easy-pass-vault-win-x64.zip` from the [latest release](https://github.com/dmakhazen/easy-pass-vault/releases/latest) and extract it into any folder.
2. Run `easy-pass-vault.exe`. If Windows shows a warning, press **More info**, then **Run anyway**: the program has no paid certificate.
3. Press **Create vault** and choose a master password.

**A forgotten master password cannot be recovered.** Write it down on paper.

Did you use version 0.27 or older? Make a copy of your `.kdbx` file first.

### Security in short

- The file has the KDBX 4 format: AES-256 and Argon2id, encrypted by the library KeePassLib. There has been no independent security audit.
- Your passwords are sent nowhere. The program goes to the internet for updates on GitHub (the check at the start can be turned off) and for a camera library, if you press **Download**.

### License

[GPL 3 or later](LICENSE). The name and the logo: [TRADEMARKS.md](TRADEMARKS.md). Libraries and the permission for .NET: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Русский

![Что умеет Easy Pass Vault](docs/images/overview-ru.png)

Бесплатное хранилище паролей и текстов для Windows. Всё лежит в одном зашифрованном файле на вашем компьютере, без аккаунта и облака.

### Как начать

1. Скачайте `easy-pass-vault-win-x64.zip` из [последнего выпуска](https://github.com/dmakhazen/easy-pass-vault/releases/latest) и распакуйте в любую папку.
2. Запустите `easy-pass-vault.exe`. Если Windows покажет предупреждение, нажмите **«Подробнее»**, затем **«Выполнить в любом случае»**: у программы нет платного сертификата.
3. Нажмите **«Создать хранилище»** и придумайте главный пароль.

**Забытый главный пароль восстановить нельзя.** Запишите его на бумаге.

Пользовались версией 0.27 или старше? Сначала сделайте копию файла `.kdbx`.

### Коротко о безопасности

- Файл в формате KDBX 4: AES-256 и Argon2id, шифрует библиотека KeePassLib. Независимой проверки безопасности не было.
- Пароли никуда не отправляются. В интернет программа ходит за обновлениями на GitHub (проверку при запуске можно выключить) и за библиотекой для камеры, если вы нажмёте **«Скачать»**.

### Лицензия

[GPL 3 или новее](LICENSE). Название и знак: [TRADEMARKS.md](TRADEMARKS.md). Библиотеки и разрешение для .NET: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
