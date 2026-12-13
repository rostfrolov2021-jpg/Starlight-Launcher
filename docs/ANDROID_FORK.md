# Starlight Android — mobile-port

Основное Android-приложение в этой ветке находится в `android/` и собирается workflow **Android app**. Это PojavLauncher с мобильной оболочкой Starlight, а не desktop C# pipeline. История `android-fork` включена без переписывания коммитов.

## Оболочка и настоящее игровое ядро

Цвета, карточки и адаптивная навигация перенесены из `src/Starlight.Mobile`. Android XML заменяет только оболочку launcher activity и главную страницу. Нижняя панель используется на телефоне, боковая — в landscape и на планшете. `LauncherActivity` связывает существующие account spinner, profile spinner, прогресс, настройки и каталог. `MainMenuFragment` вызывает обычный Pojav `LAUNCH_GAME`; за кнопкой нет заглушки или внешнего приложения.

Игровой путь полностью Android:

1. `MinecraftDownloader` загружает metadata, assets, библиотеки и client JAR, обрабатывает наследование.
2. `NewJREUtil` выбирает и распаковывает встроенную Android Java. Добавлена Java 8 в общий выбор runtime; одновременная первая распаковка и запуск синхронизированы.
3. `Tools` готовит Minecraft/JVM arguments, classpath и natives.
4. `JREUtils`, `VMLauncher` и `jni/jre_launcher.c` загружают JVM через JNI. LWJGL, OpenGL/GLES renderer, звук и ввод остаются Pojav-компонентами.
5. `MainActivity`, `MinecraftGLSurface`, `CustomControlsActivity` и `customcontrols/` управляют игрой и раскладками экранных кнопок. Их раскладки не заменены оболочкой.
6. `FabriclikeDownloadTask`, `ForgeDownloadTask`, `JavaGUILauncherActivity` и `forge_installer` устанавливают загрузчики в Android runtime. Локальный профиль может создавать сборки и пользоваться каталогом. `LoaderLibraries` проверяет библиотеки загрузчиков и получает недостающие JAR из разрешённых Maven-репозиториев с проверкой SHA-1. Для Fabric и Quilt профиль сохраняется после установки библиотек. `MinecraftDownloader` отдельно проверяет базовую Minecraft Java. Полная игра требует соответствующего доступа. Для модпаков используются Modrinth и, при наличии ключа, CurseForge. Для отдельных модов `ModFiles` выбирает основной JAR Modrinth, а `SingleModInstaller` проверяет контрольную сумму и архив перед сохранением в mods активного профиля. Зависимости отдельных модов устанавливаются вручную.

В `Tools.compareSHA1` ошибка чтения больше не считается совпадением хеша. Непрочитанный файл подлежит повторной загрузке.

`src/Starlight.Android` и `src/Starlight.Mobile` сохранены как предыдущий Avalonia-каркас; они не являются выпускаемым игровым APK этой ветки. Workflow старого companion не публикует конфликтующий Android-артефакт на `mobile-port`. C#-правки экспериментального desktop pipeline из другой рабочей копии сюда не перенесены.

## Сборка и комплектность

Нужны Linux, Python 3.11+, JDK 8 и 17, Android SDK 34, build-tools 34.0.0, NDK 25.2.9519653.

```sh
cd android
python3 scripts/prepare-runtime-assets.py
bash scripts/languagelist_updater.sh
./gradlew :app_pojavlauncher:assembleDebug
python3 scripts/verify-apk.py app_pojavlauncher/build/outputs/apk/debug/app_pojavlauncher-debug.apk
```

`prepare-runtime-assets.py` использует фиксированные URL и SHA-256. Java 17/21 берутся из собственного `android-runtime` release. Java 8 (8u442) извлекается из официального Pojav APK `gladiolus`: standalone upstream-архив с именем `jre8-arm64` оказался Darwin/iOS и не используется. Скрипт проверяет `release`, major, ELF64 и AArch64 `libjvm.so`. Если любого runtime нет, сборка останавливается.

После сборки проверяется уже APK: CRC ZIP, Java 8/17/21, JNI, LWJGL, GL4ES, OpenAL, AWT, Forge installer и DEX. `apksigner verify` проверяет подпись. CI создаёт `Starlight-Android-arm64.apk` и `SHA256SUMS.txt`, публикует отдельный prerelease с тегом `android-mobile-<commit>` и ссылкой на исходный commit. Статус Windows latest release не меняется.

Это installable preview с существующим debug keystore форка и package ID `company.starlight.launcher.debug`. Production signing должен использовать отдельный приватный ключ. Эта сборка не заявляется опубликованной в Google Play.

## Приёмка на телефоне

Язык выбирается в главном экране настроек (система / русский / English); старый флаг force_english сохраняется при миграции. LocaleUtils создаёт отдельную конфигурацию приложения, системный язык не меняется. Фиолетовые цвета, обычные и MineButton-кнопки, поля и диалоги используют общие ресурсы темы; игровые координаты управления и пользовательские иконки не изменяются.

AndroidUpdateManager живёт во ViewModel активности, выполняет сеть и проверку APK в фоновом потоке. Он читает только Android-релизы android-mobile-* с android-update.json и совместимым package/minSdk, сравнивает versionCode. Обновление скачивается в закрытый cache/updates; частичный файл удаляется при отмене или ошибке. Перед доступом установщика проверяются размер, SHA-256, package, versionCode и сертификат установленной версии. FileProvider открывает только каталог обновлений и выдаёт временное разрешение чтения. Установка требует нажатия пользователя и штатного подтверждения Android. Автопроверку можно выключить; автоматического скачивания и установки нет.

create-update-manifest.py получает номер версии, minSdk и пакет из уже подписанного APK. Метаданные публикуются в том же релизе и не используют Windows latest. Unit-тесты проверяют отбрасывание чужого пакета, хоста, HTTP, другого канала, несовпадающих тегов, некорректного хеша, схемы и размера. На телефоне дополнительно проверить обновление с предыдущей подписанной версии, отказ/возврат из системного установщика, отмену скачивания, смену ориентации и языка.

Сборка и проверка пакета не доказывают работу драйверов или совместимость модпака. Для ARM64 телефона: проверить запуск и смену ориентации оболочки, вход, создание Vanilla 1.16.5/1.20.1/1.21.1, загрузку мира, звук/ввод, Fabric/Forge, импорт модпака, возврат после игры и повторный запуск. Для ошибки сохранить игровой журнал кнопкой «Поделиться журналом». Нужна отдельная проверка каждого рендерера на Adreno/Mali. Автоматической миграции профилей из старого Avalonia-приложения нет.
