# Сторонние компоненты

Easy Pass Vault распространяется под GNU GPL версии 3 или более поздней (`LICENSE`). Ниже — чужой код, шрифты и рисунки внутри программы и их лицензии.

In English: this file lists the code, fonts, colors and drawings of other authors inside the program, with their copyright lines and licenses. KeePassLib is changed; the changes and their date are in `licenses/KeePassLib/CHANGES.md`. The full texts of the licenses are at the end of this file and in the folder `licenses`.

- KeePassLib.Standard 2.57.1: неофициальная адаптация KeePassLib, Dominik Reichl / Werdes. https://www.nuget.org/packages/KeePassLib.Standard/2.57.1 . Исходники: https://github.com/werdes/KeePassLib.Standard . Метаданные пакета указывают commit `80c12888884702538074d1827fe23173417a1f0e` и лицензию `GPL-2.0-or-later`. Copyright (C) 2003-2024 Dominik Reichl. Программа использует библиотеку по GPL версии 3: это разрешают слова «or (at your option) any later version» в заголовках файлов.
- В приложении собирается локальная копия исходников этого commit в `vendor/KeePassLib`. Изменения описаны в `vendor/KeePassLib/CHANGES.md`, текст лицензии сохранён в `vendor/KeePassLib/LICENSE`. В архиве выпуска оба файла лежат в `licenses/KeePassLib`.
- Внутри KeePassLib: Blake2b по образцу кода Samuel Neves и Argon2 по образцу кода Daniel Dinu и Dmitry Khovratovich, оба образца — CC0 1.0.
- Microsoft .NET / WPF и обновлённые Microsoft-пакеты зафиксированы в `packages.lock.json`. Copyright (c) .NET Foundation and Contributors, лицензия MIT, её текст — в конце этого файла. Среда .NET входит в EXE. Для нескольких её файлов Microsoft указывает другие лицензии (https://github.com/dotnet/core/blob/main/license-information-windows.md): .NET Library License — для `coreclr.dll` и среды внутри однофайлового EXE, `Microsoft.DiaSymReader.Native.amd64.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll` и `wpfgfx_cor3.dll`, Windows SDK License (https://learn.microsoft.com/legal/windows-sdk/license) — для `D3DCompiler_47_cor3.dll`. Текст .NET Library License и сведения о чужом коде внутри .NET лежат в архиве выпуска, в `licenses/dotnet`; текст Windows SDK License — по ссылке выше.
- Для этих файлов автор программы даёт дополнительное разрешение по пункту 7 GNU GPL версии 3. **Additional permission under GNU GPL version 3 section 7.** If you modify this program, or any covered work, by linking or combining it with the Microsoft .NET runtime and Windows Presentation Foundation (or a modified version of them), containing parts covered by the terms of the Microsoft .NET Library License or the Windows SDK License, the licensors of this program grant you additional permission to convey the resulting work. This permission covers the code of Easy Pass Vault only, not KeePassLib. **Дополнительное разрешение по пункту 7 GNU GPL версии 3.** Если вы изменяете эту программу или произведение на её основе, связывая или объединяя их со средой Microsoft .NET и Windows Presentation Foundation (или их изменёнными версиями), части которых распространяются на условиях Microsoft .NET Library License или Windows SDK License, правообладатели этой программы дополнительно разрешают вам распространять полученный результат. Разрешение относится только к коду Easy Pass Vault и не относится к KeePassLib.
- Чужой код внутри WPF: zlib 1.2.11, Copyright (C) 1995-2017 Jean-loup Gailly and Mark Adler, и Json.NET, Copyright (c) 2007 James Newton-King, лицензия MIT. Текст лицензии zlib — в конце этого файла.
- ZXing.Net 0.16.11 (Michael Jahn, порт библиотеки ZXing): чтение QR-кода с картинки, только в версии для Windows. https://www.nuget.org/packages/ZXing.Net/0.16.11 . Исходники: https://github.com/micjahn/ZXing.Net/tree/v0.16.11.0 . Copyright 2007 ZXing authors. Лицензия Apache-2.0, её текст — в конце этого файла. Библиотека не изменена.
- Phosphor Icons 2.1.1: шестерёнка на кнопке меню и глобус на стартовом экране (начертание Regular), значки папок и корзины (начертание Fill). https://phosphoricons.com . Исходники: https://github.com/phosphor-icons/core . Copyright (c) 2023 Phosphor Icons, лицензия MIT, её текст — в конце этого файла. Рисунки не изменены.
- Знак GitHub (Invertocat) на стартовом экране принадлежит GitHub, Inc. и не распространяется под лицензией этой программы. Контур взят без изменений из официального файла `GitHub_Invertocat_White.svg`: https://brand.github.com/foundations/logo . Знак стоит только у ссылки на исходный код; GitHub не делал и не проверял эту программу.
- SharpZipLib 1.4.2 — транзитивная зависимость адаптации; сжатие хранилищ отключено. https://www.nuget.org/packages/SharpZipLib/1.4.2 . Исходники: https://github.com/icsharpcode/SharpZipLib/tree/v1.4.2 . Copyright © 2000-2018 SharpZipLib Contributors, лицензия MIT, её текст — в конце этого файла. Библиотека не изменена.
- Шрифты интерфейса: 20 семейств с Google Fonts, у каждого начертания Regular и SemiBold. Файлы лежат внутри EXE, в Windows не устанавливаются. Лицензия SIL Open Font License 1.1, текст для каждого шрифта — в `licenses/fonts`, в архиве выпуска там же. Из файлов `SemiBold` шрифтов Google Sans и JetBrains Mono убрана таблица `STAT`: из-за неё Windows неверно определяла толщину. Остальные файлы не изменены.
  - Golos Text: Copyright 2019 The Golos Text Project Authors (https://github.com/googlefonts/golos-text)
  - Google Sans: Copyright 2025 The Google Sans Project Authors (https://github.com/googlefonts/googlesans)
  - Inter: Copyright 2020 The Inter Project Authors (https://github.com/rsms/inter)
  - Onest: Copyright 2021 The Onest Project Authors (https://github.com/googlefonts/onest)
  - Manrope: Copyright 2018 The Manrope Project Authors (https://github.com/googlefonts/manrope)
  - Geologica: Copyright 2020 The Geologisk Project Authors (https://github.com/monokromskriftforlag/geologisk)
  - Wix Madefor Text: Copyright 2023 The Wix Madefor Project Authors (https://github.com/wix/wixmadefor)
  - Commissioner: Copyright 2019 The Commissioner Project Authors (https://github.com/kosbarts/Commissioner)
  - Geist: Copyright 2024 The Geist Project Authors (https://github.com/vercel/geist-font.git)
  - Rubik: Copyright 2015 The Rubik Project Authors (https://github.com/googlefonts/rubik)
  - Montserrat: Copyright 2024 The Montserrat.Git Project Authors (https://github.com/JulietaUla/Montserrat.git)
  - Nunito: Copyright 2014 The Nunito Project Authors (https://github.com/googlefonts/nunito)
  - Mulish: Copyright 2016 The Mulish Project Authors (https://github.com/googlefonts/mulish)
  - Source Sans 3: Copyright 2010-2020 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. All Rights Reserved. Source is a trademark of Adobe in the United States and/or other countries.
  - Sofia Sans: Copyright 2019 The Sofia Sans Project Authors (https://github.com/lettersoup/Sofia-Sans)
  - Literata: Copyright 2017 The Literata Project Authors (https://github.com/googlefonts/literata)
  - JetBrains Mono: Copyright 2020 The JetBrains Mono Project Authors (https://github.com/JetBrains/JetBrainsMono)
  - TikTok Sans: Copyright 2024 TikTok Inc. (https://github.com/tiktok/TikTokSans)
  - Roboto: Copyright 2011 The Roboto Project Authors (https://github.com/googlefonts/roboto-classic)
  - IBM Plex Sans: Copyright © 2017 IBM Corp. with Reserved Font Name "Plex"
- Темы интерфейса: цвета 15 готовых тем взяты из палитр их авторов, все под лицензией MIT, её текст — в конце этого файла. «Светлая зелёная» — собственная тема программы. Что изменено — в разделе «Отступления от палитр авторов в темах».
  - Nord: Copyright (c) 2016-present Sven Greb <development@svengreb.de> (https://www.svengreb.de) (https://github.com/nordtheme/nord)
  - Catppuccin Latte, Catppuccin Frappé: Copyright (c) 2021 Catppuccin (https://github.com/catppuccin/palette)
  - GitHub Light, GitHub Dimmed (Primer): Copyright (c) 2018 GitHub Inc. (https://github.com/primer/primitives)
  - Iceberg Light: Copyright (c) 2014 cocopon <cocopon@me.com> (https://github.com/cocopon/iceberg.vim)
  - Flexoki Light: Copyright (c) 2023 Steph Ango (https://github.com/kepano/flexoki)
  - Noctis Hibernus: Copyright (c) 2018 Liviu Schera (https://github.com/liviuschera/noctis)
  - Rosé Pine Dawn, Rosé Pine Moon: Copyright (c) mvllow (https://github.com/rose-pine/palette)
  - Zenwritten Light, Seoulbones Dark: Copyright (c) 2022 Michael Chris Lopez (https://github.com/zenbones-theme/zenbones.nvim)
  - Everforest Dark: Copyright (c) 2019 sainnhe (https://github.com/sainnhe/everforest)
  - Gruvbox Material Dark: Copyright (c) 2020 sainnhe (https://github.com/sainnhe/gruvbox-material)
  - Selenized Dark: Copyright (c) 2021 Jan Warchoł (https://github.com/jan-warchol/selenized)
  - Зелёный и розовый цвет папок в Rosé Pine Dawn и Rosé Pine Moon взяты из Dawnfox и Duskfox: Copyright (c) 2021 James Simpson (https://github.com/EdenEast/nightfox.nvim)

Две библиотеки в программу и в архив выпуска не входят. Пользователь может скачать их сам, если камера не включается обычным способом: кнопка «Скачать … МБ» в окне импорта кодов. Программа берёт их с `api.nuget.org`, проверяет отпечаток и загружает только нужные файлы:

- Microsoft.Windows.SDK.NET.Ref 10.0.26100.87, Microsoft: https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref/10.0.26100.87 . Лицензия Windows SDK: https://aka.ms/WinSDKLicenseURL .
- OpenCvSharp4.runtime.win 4.14.0.20261127, shimat: https://www.nuget.org/packages/OpenCvSharp4.runtime.win/4.14.0.20261127 . Лицензия Apache-2.0. Программа берёт из пакета два файла: `OpenCvSharpExtern.dll` с библиотекой OpenCV (Apache-2.0, https://github.com/opencv/opencv) и `opencv_videoio_ffmpeg4140_64.dll` с FFmpeg (LGPL версии 2.1 или более поздней, https://github.com/opencv/opencv/blob/4.x/3rdparty/ffmpeg/license.txt).

Выпуски публикуются на https://github.com/dmakhazen/easy-pass-vault/releases . В архиве рядом с EXE лежат `LICENSE`, `TRADEMARKS.md`, этот файл, папка `licenses` и `SOURCE.txt` со ссылками на исходный код этой версии и библиотек.

KeePassLib.Standard не равнозначен официальному релизу KeePass. Проверка известных уязвимостей NuGet не заменяет аудит.

## MIT License (.NET, SharpZipLib, Json.NET, Phosphor Icons, темы интерфейса)

Copyright (c) .NET Foundation and Contributors. All rights reserved.

Copyright © 2000-2018 SharpZipLib Contributors

Copyright (c) 2007 James Newton-King

Copyright (c) 2023 Phosphor Icons

Copyright (c) 2016-present Sven Greb <development@svengreb.de> (https://www.svengreb.de)

Copyright (c) 2021 Catppuccin

Copyright (c) 2018 GitHub Inc.

Copyright (c) 2014 cocopon <cocopon@me.com>

Copyright (c) 2023 Steph Ango

Copyright (c) 2018 Liviu Schera

Copyright (c) mvllow

Copyright (c) 2022 Michael Chris Lopez

Copyright (c) 2019 sainnhe

Copyright (c) 2020 sainnhe

Copyright (c) 2021 Jan Warchoł

Copyright (c) 2021 James Simpson

```text
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Отступления от палитр авторов в темах

Слева цвет автора, справа цвет в программе. Поправлено, чтобы текст читался (контраст не меньше 4,5:1), значки были видны (не меньше 3:1), а цвета папок различались.

- Catppuccin Latte: ссылки и заголовки #8839EF → #743AC6; предупреждения #DF8E1D → #805823; красный текст #D20F39 → #C80A35; папка: без цвета #179299 → #12848C; папка: зелёный #40A02B → #39880F; папка: розовый #EA76CB → #C345A4; папка: оранжевый #FE640B → #D84201; папка: серый #7C7F93 → #77758B.
- GitHub Light: ссылки и заголовки #0969DA → #0B61C6; предупреждения #9A6700 → #865C0E.
- Iceberg Light: ссылки и заголовки #2D539E → #2D529C; предупреждения #C57339 → #8E4D1A; красный текст #CC517A → #A8335F; второй текст #616476 → #515467; папка: без цвета #3F83A6 → #2E769A; папка: зелёный #668E3D → #5C7828; папка: розовый #CC517A → #B34B73; папка: красный #CC3768 → #D51E5D; папка: оранжевый #C57339 → #AF5620; папка: серый #8389A3 → #716C82.
- Flexoki Light: ссылки и заголовки #24837B → #1C6C66; предупреждения #AD8301 → #664D01; второй текст #6F6E69 → #575653; главная кнопка #24837B → #1C6C66; папка: серый #878580 → #6F6E69.
- Noctis Hibernus: ссылки и заголовки #009999 → #005661; предупреждения #F49725 → #7B5A1B; красный текст #E34E1C → #BE3A07; второй текст #71838E → #40646F; главная кнопка #009999 → #0D7979; папка: без цвета #009999 → #0D8887; папка: зелёный #00B368 → #168C48; папка: синий #0094F0 → #077BDD; папка: розовый #FF5792 → #E42978; папка: красный #E34E1C → #DD4312; папка: оранжевый #F49725 → #BC6203; папка: серый #71838E → #6C7C89.
- Rosé Pine Dawn: предупреждения #EA9D34 → #815720; красный текст #B4637A → #A05169; второй текст #797593 → #625E7C; папка: зелёный #618774 → #568769; папка: синий #56949F → #49849C; папка: фиолетовый #907AA9 → #8D70AE; папка: розовый #D685AF → #B65F97; папка: красный #B4637A → #B36465; папка: оранжевый #EA9D34 → #BA6809; папка: серый #9893A5 → #897882.
- Zenwritten Light: папка: без цвета #5C5C5C → #5C6962; папка: фиолетовый #88507D → #7C5688; папка: серый #C6C3C3 → #5C4D56.
- Nord: ссылки и заголовки #88C0D0 → #95C6D5; красный текст #BF616A → #FFA0A6; папка: фиолетовый #B48EAD → #A093D7; папка: розовый #C08DA9 → #C18FAA; папка: красный #BF616A → #E97A8B.
- Catppuccin Frappé: красный текст #E78284 → #EA999C.
- Everforest Dark: красный текст #E67E80 → #FEA0A0; второй текст #9DA9A0 → #B1BDB4; папка: без цвета #83C092 → #69C290; папка: синий #7FBBB3 → #77BCC1; папка: фиолетовый #D699B6 → #B998C4; папка: розовый #D699B6 → #E79AB0; папка: красный #E67B7F → #E48283; папка: серый #859289 → #97A496.
- Rosé Pine Moon: красный текст #EB6F92 → #F0789B; второй текст #908CAA → #A29FBC.
- GitHub Dimmed: ссылки и заголовки #478BE6 → #6FA6F1; предупреждения #C69026 → #CA9836; красный текст #E5534B → #F27D83; второй текст #9198A1 → #9EA5AE.
- Gruvbox Material Dark: ссылки и заголовки #E78A4E → #E5A774; красный текст #EA6962 → #FD8A81; второй текст #A89984 → #D4BE98; папка: без цвета #89B482 → #71B37F; папка: синий #7DAEA3 → #6AB0B5; папка: фиолетовый #D3869B → #B292BD.
- Selenized Dark: ссылки и заголовки #41C7B9 → #80CFC8; предупреждения #DBB32D → #DAB639; красный текст #FA5750 → #FFA095; второй текст #ADBCBC → #CAD8D9; папка: синий #4695F7 → #58A3FF; папка: фиолетовый #AF88EB → #BD96FA; папка: красный #FA5750 → #FF726A.
- Seoulbones Dark: ссылки и заголовки #97BDDE → #A8CFF1; красный текст #E388A3 → #F9B9CA; папка: фиолетовый #A5A6C5 → #A8A6D4; папка: розовый #E388A3 → #D894C1; папка: красный #E388A3 → #EC8E91; папка: оранжевый #FFDF9B → #FADB98; папка: серый #ACA6A1 → #AEA9A4.

Цветов, которых в палитрах авторов нет:

- фон списка, выбранная строка, наведение, линии, рамки полей, неактивные кнопки, жёлтые и красные подложки, квадраты с буквами — смеси цветов темы, подогнанные под нужный контраст;
- второй текст в Iceberg Light, Nord и Seoulbones Dark — смесь основного текста с фоном;
- жёлтые отметки поиска в светлых темах, кроме Flexoki Light, и оранжевая отметка текущего совпадения — подобраны для программы;
- выбранная строка в Zenwritten Light и фон обычных кнопок в Seoulbones Dark — подобраны вручную;
- фон дерева папок в Seoulbones Dark — фон темы, затемнённый на пятую часть.

## zlib License (zlib)

Copyright (C) 1995-2017 Jean-loup Gailly and Mark Adler

```text
This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
   claim that you wrote the original software. If you use this software
   in a product, an acknowledgment in the product documentation would be
   appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
   misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```

## Apache License 2.0 (ZXing.Net)

```text
                              Apache License
                        Version 2.0, January 2004
                     http://www.apache.org/licenses/

TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

1. Definitions.

   "License" shall mean the terms and conditions for use, reproduction,
   and distribution as defined by Sections 1 through 9 of this document.

   "Licensor" shall mean the copyright owner or entity authorized by
   the copyright owner that is granting the License.

   "Legal Entity" shall mean the union of the acting entity and all
   other entities that control, are controlled by, or are under common
   control with that entity. For the purposes of this definition,
   "control" means (i) the power, direct or indirect, to cause the
   direction or management of such entity, whether by contract or
   otherwise, or (ii) ownership of fifty percent (50%) or more of the
   outstanding shares, or (iii) beneficial ownership of such entity.

   "You" (or "Your") shall mean an individual or Legal Entity
   exercising permissions granted by this License.

   "Source" form shall mean the preferred form for making modifications,
   including but not limited to software source code, documentation
   source, and configuration files.

   "Object" form shall mean any form resulting from mechanical
   transformation or translation of a Source form, including but
   not limited to compiled object code, generated documentation,
   and conversions to other media types.

   "Work" shall mean the work of authorship, whether in Source or
   Object form, made available under the License, as indicated by a
   copyright notice that is included in or attached to the work
   (an example is provided in the Appendix below).

   "Derivative Works" shall mean any work, whether in Source or Object
   form, that is based on (or derived from) the Work and for which the
   editorial revisions, annotations, elaborations, or other modifications
   represent, as a whole, an original work of authorship. For the purposes
   of this License, Derivative Works shall not include works that remain
   separable from, or merely link (or bind by name) to the interfaces of,
   the Work and Derivative Works thereof.

   "Contribution" shall mean any work of authorship, including
   the original version of the Work and any modifications or additions
   to that Work or Derivative Works thereof, that is intentionally
   submitted to Licensor for inclusion in the Work by the copyright owner
   or by an individual or Legal Entity authorized to submit on behalf of
   the copyright owner. For the purposes of this definition, "submitted"
   means any form of electronic, verbal, or written communication sent
   to the Licensor or its representatives, including but not limited to
   communication on electronic mailing lists, source code control systems,
   and issue tracking systems that are managed by, or on behalf of, the
   Licensor for the purpose of discussing and improving the Work, but
   excluding communication that is conspicuously marked or otherwise
   designated in writing by the copyright owner as "Not a Contribution."

   "Contributor" shall mean Licensor and any individual or Legal Entity
   on behalf of whom a Contribution has been received by Licensor and
   subsequently incorporated within the Work.

2. Grant of Copyright License. Subject to the terms and conditions of
   this License, each Contributor hereby grants to You a perpetual,
   worldwide, non-exclusive, no-charge, royalty-free, irrevocable
   copyright license to reproduce, prepare Derivative Works of,
   publicly display, publicly perform, sublicense, and distribute the
   Work and such Derivative Works in Source or Object form.

3. Grant of Patent License. Subject to the terms and conditions of
   this License, each Contributor hereby grants to You a perpetual,
   worldwide, non-exclusive, no-charge, royalty-free, irrevocable
   (except as stated in this section) patent license to make, have made,
   use, offer to sell, sell, import, and otherwise transfer the Work,
   where such license applies only to those patent claims licensable
   by such Contributor that are necessarily infringed by their
   Contribution(s) alone or by combination of their Contribution(s)
   with the Work to which such Contribution(s) was submitted. If You
   institute patent litigation against any entity (including a
   cross-claim or counterclaim in a lawsuit) alleging that the Work
   or a Contribution incorporated within the Work constitutes direct
   or contributory patent infringement, then any patent licenses
   granted to You under this License for that Work shall terminate
   as of the date such litigation is filed.

4. Redistribution. You may reproduce and distribute copies of the
   Work or Derivative Works thereof in any medium, with or without
   modifications, and in Source or Object form, provided that You
   meet the following conditions:

   (a) You must give any other recipients of the Work or
       Derivative Works a copy of this License; and

   (b) You must cause any modified files to carry prominent notices
       stating that You changed the files; and

   (c) You must retain, in the Source form of any Derivative Works
       that You distribute, all copyright, patent, trademark, and
       attribution notices from the Source form of the Work,
       excluding those notices that do not pertain to any part of
       the Derivative Works; and

   (d) If the Work includes a "NOTICE" text file as part of its
       distribution, then any Derivative Works that You distribute must
       include a readable copy of the attribution notices contained
       within such NOTICE file, excluding those notices that do not
       pertain to any part of the Derivative Works, in at least one
       of the following places: within a NOTICE text file distributed
       as part of the Derivative Works; within the Source form or
       documentation, if provided along with the Derivative Works; or,
       within a display generated by the Derivative Works, if and
       wherever such third-party notices normally appear. The contents
       of the NOTICE file are for informational purposes only and
       do not modify the License. You may add Your own attribution
       notices within Derivative Works that You distribute, alongside
       or as an addendum to the NOTICE text from the Work, provided
       that such additional attribution notices cannot be construed
       as modifying the License.

   You may add Your own copyright statement to Your modifications and
   may provide additional or different license terms and conditions
   for use, reproduction, or distribution of Your modifications, or
   for any such Derivative Works as a whole, provided Your use,
   reproduction, and distribution of the Work otherwise complies with
   the conditions stated in this License.

5. Submission of Contributions. Unless You explicitly state otherwise,
   any Contribution intentionally submitted for inclusion in the Work
   by You to the Licensor shall be under the terms and conditions of
   this License, without any additional terms or conditions.
   Notwithstanding the above, nothing herein shall supersede or modify
   the terms of any separate license agreement you may have executed
   with Licensor regarding such Contributions.

6. Trademarks. This License does not grant permission to use the trade
   names, trademarks, service marks, or product names of the Licensor,
   except as required for reasonable and customary use in describing the
   origin of the Work and reproducing the content of the NOTICE file.

7. Disclaimer of Warranty. Unless required by applicable law or
   agreed to in writing, Licensor provides the Work (and each
   Contributor provides its Contributions) on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
   implied, including, without limitation, any warranties or conditions
   of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
   PARTICULAR PURPOSE. You are solely responsible for determining the
   appropriateness of using or redistributing the Work and assume any
   risks associated with Your exercise of permissions under this License.

8. Limitation of Liability. In no event and under no legal theory,
   whether in tort (including negligence), contract, or otherwise,
   unless required by applicable law (such as deliberate and grossly
   negligent acts) or agreed to in writing, shall any Contributor be
   liable to You for damages, including any direct, indirect, special,
   incidental, or consequential damages of any character arising as a
   result of this License or out of the use or inability to use the
   Work (including but not limited to damages for loss of goodwill,
   work stoppage, computer failure or malfunction, or any and all
   other commercial damages or losses), even if such Contributor
   has been advised of the possibility of such damages.

9. Accepting Warranty or Additional Liability. While redistributing
   the Work or Derivative Works thereof, You may choose to offer,
   and charge a fee for, acceptance of support, warranty, indemnity,
   or other liability obligations and/or rights consistent with this
   License. However, in accepting such obligations, You may act only
   on Your own behalf and on Your sole responsibility, not on behalf
   of any other Contributor, and only if You agree to indemnify,
   defend, and hold each Contributor harmless for any liability
   incurred by, or claims asserted against, such Contributor by reason
   of your accepting any such warranty or additional liability.

END OF TERMS AND CONDITIONS
```

## SIL Open Font License 1.1 (шрифты интерфейса)

```text
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded,
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.
```
