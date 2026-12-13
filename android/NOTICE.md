# Происхождение

Эта папка — производная работа от **PojavLauncher** (https://github.com/PojavLauncherTeam/PojavLauncher),
коммит `b12ad04` (23.09.2025, проект помечен как «Discontinued»), лицензия **GNU LGPL v3.0**.
Авторские права на исходный код принадлежат авторам PojavLauncher; полный текст лицензии — в файле `LICENSE`.

## Что изменено в Starlight

* идентификатор приложения `company.starlight.launcher`, название «Starlight», иконка;
* цветовая схема из десктопного Starlight;
* только архитектура `arm64-v8a` (удалены библиотеки и сборка для armeabi-v7a, x86, x86_64);
* удалены ключ подписи Google Play и сборка `gplay`, принадлежавшие авторам исходного проекта;
* удалены файлы политики конфиденциальности и конфигурация Crowdin оригинала.

Готовые нативные библиотеки (`app_pojavlauncher/src/main/jniLibs/arm64-v8a`), JAR-компоненты LWJGL/Cacio и GLFW-заглушка
взяты из того же коммита PojavLauncher без изменений. Java 17/21 собраны в CI из
https://github.com/PojavLauncherTeam/android-openjdk-build-multiarch (см. `.github/workflows/build-android-jre.yml`);
источник готового Android Java 8 указан ниже.

## Интеграция в mobile-port

Оболочка Android адаптирована по `src/Starlight.Mobile`: карточки, цвета, навигация и широкая раскладка. Игровая activity, редактор управления, JNI, рендереры, загрузчики и каталог модпаков основаны на Pojav. Добавлены проверки комплектности APK, синхронизация первой распаковки Java 8 и исправление ошибочного успеха SHA-1 при ошибке чтения.

В этой сборке Java 17/21 берутся из `android-runtime` release Starlight (архивы от 2026-11-10). Java 8u442 — из `assets/components/jre` официального [PojavLauncher gladiolus APK](https://github.com/PojavLauncherTeam/PojavLauncher/releases/tag/gladiolus), с сохранением файлов лицензий в universal archive. Исходники и рецепты runtime: [android-openjdk-build-multiarch](https://github.com/PojavLauncherTeam/android-openjdk-build-multiarch); происхождение и версия upstream также записаны в `release` внутри runtime. OpenJDK использует собственные лицензии, включая GPLv2 with Classpath Exception; они не заменяются LGPL приложения. Все URL и SHA-256 закреплены в `scripts/prepare-runtime-assets.py`.

## Компоненты для Minecraft 26.3

* [Android OpenJDK 25.0.5](https://github.com/AngelAuraMC/angelauramc-openjdk-build/releases/tag/download_jre25) от AngelAuraMC. Лицензии сохранены в legal внутри архива. [Исходники и сборка](https://github.com/AngelAuraMC/angelauramc-openjdk-build).
* [MojoLauncher justicia-h2](https://github.com/MojoLauncher/MojoLauncher/releases/tag/justicia-h2) поставляет библиотеки SDL3, LTW, shaderc и SPIRV-Cross. Используются [JNI-классы MojoSDL](https://github.com/MojoLauncher/MojoSDL/tree/b997051f89c348168788730e732979e1af2aa995/jni_bindings). Файл sdl_starlight.c реализует интерфейс видео для Starlight.
* [LWJGL 3.4.3 для ARM64](https://github.com/FlameLaunchers/FlameLauncher-SDL3/releases/tag/lwjgl-v3.4.3-1) из FlameLauncher-SDL3. [Лицензии компонентов](https://github.com/FlameLaunchers/FlameLauncher-SDL3/tree/main/licenses). Имена библиотек изменены для совместной установки со старым GLFW.
* libc++_shared.so из Android NDK r25c. Скрипт подготовки графических компонентов и контрольные суммы находятся в scripts/prepare-sdl.py.

Minecraft — торговая марка Mojang/Microsoft. Starlight — независимый проект, не связан с Mojang, Microsoft или авторами PojavLauncher.
