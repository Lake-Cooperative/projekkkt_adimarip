# Эксплуатационное развёртывание демонстрационного реестра

**Не обрабатывайте реальные оповещения и персональные данные.** Это только
инфраструктурный профиль с HTTPS; он **не** реализует настоящие каналы доставки,
государственную идентификацию и юридически значимый документооборот.

## Перед запуском

1. Требуются Linux-сервер с Docker Compose, доступные порты 80/443, DNS A/AAAA,
   указывающие на сервер, и возможность Caddy получить ACME-сертификат.
2. Создайте собственный `.env` (не коммитьте его в Git):

```env
APP_DOMAIN=registry.example.org
POSTGRES_DB=adimarip
POSTGRES_USER=adimarip
POSTGRES_PASSWORD=REPLACE_WITH_STRONG_RANDOM_DB_PASSWORD
JWT_SECRET=REPLACE_WITH_DISTINCT_RANDOM_SECRET_MIN_32_BYTES
BOOTSTRAP_ADMIN_USERNAME=initial-engineer
BOOTSTRAP_ADMIN_PASSWORD=REPLACE_WITH_DISTINCT_RANDOM_ADMIN_PASSWORD_MIN_16
```

3. Поменяйте **все** заглушки на разные случайные пароли. Подключите регулярные
   резервные копии PostgreSQL с проверкой восстановления, ограничьте вход по SSH,
   настройте firewall, ограничьте доступ к серверу и мониторинг.
4. Запуск: `docker compose -f docker_compose.prod.yml up -d --build`.
5. После первого входа инженера создайте нужные роли (системные уже есть, кастомные — в разделе «Роли и права»)
   и отдельные учётные записи, удалите
   `BOOTSTRAP_ADMIN_PASSWORD` / `BOOTSTRAP_ADMIN_USERNAME` из `.env` и перезапустите
   API. Настройте ротацию и хранение секретов вне репозитория.

## Проверка

```bash
docker compose -f docker_compose.prod.yml ps
curl -f https://registry.example.org/api/health
curl -f https://registry.example.org/api/ready
```

При `Demo__Enabled=false` демонстрационная доставка и массовое оповещение возвращают 501, а фоновый обработчик
рассылок не запускается. Не заменяйте этот ответ статусом «доставлено» без реальной интеграции: новый провайдер
подключается реализацией `IChannelSender` (см. [`ARCHITECTURE.md`](ARCHITECTURE.md)).
База и API во внешней сети портов не публикуют; запросы идут
`Caddy HTTPS -> Nginx frontend -> ASP.NET /api -> PostgreSQL`.

## Обновление существующей установки

Выпуск №70 добавляет миграцию `202611190006_RolesAndBroadcasts` (роли, рассылки, новые столбцы). Перед обновлением:
`scripts/backup-db.sh`, затем `docker compose -f docker_compose.prod.yml up -d --build`; миграция применится при старте API.
Очередь рассылок хранится в памяти процесса — запускайте **один** экземпляр API.

Канонический EF snapshot пока не восстановлен: перед следующими миграциями
читайте `docs/DATABASE_MIGRATIONS.md`. Автоматическое применение миграций при
старте API удобно для учебного стенда, но должно быть вынесено из web-процесса
перед серьёзной эксплуатацией.

## Автоматический деплой (CD)

`.github/workflows/cd.yml` запускается на каждый push в `main` и на теги `v*`
(плюс ручной запуск через *Actions → CD → Run workflow*). Конвейер:

1. Ждёт успешного CI (`.github/workflows/ci.yml`) на том же коммите.
2. Собирает образы `backend` и `frontend` и публикует их в GitHub Container
   Registry: `ghcr.io/<repo>-backend` и `ghcr.io/<repo>-frontend`. Теги:
   для `main` — `<ветка>-<коммит>` и `latest`, для тега — имя тега.
3. При заданных секретах (ниже) деплоит на сервер по SSH: делает резервную
   копию БД (`scripts/backup-db.sh`), переключает репозиторий на тот же коммит,
   тянет образы и выполняет `docker compose -f docker_compose.cd.yml up -d`,
   затем проверяет `/api/ready`. `docker_compose.cd.yml` использует то же имя
   проекта (`adimarip-prod`), что и `docker_compose.prod.yml`, поэтому
   обновление происходит на месте: контейнеры и том `pgdata` переиспользуются.

Если секреты не заданы, шаг 3 пропускается (образы при этом публикуются).

### Секреты и переменные

| Имя | Тип | Обязателен | Назначение |
|---|---|---|---|
| `DEPLOY_SSH_HOST` | secret | да | Адрес сервера (DNS или IP). |
| `DEPLOY_SSH_USER` | secret | да | Пользователь SSH с доступом к каталогу деплоя. |
| `DEPLOY_SSH_KEY` | secret | да | Приватный ключ SSH; публичная часть — в `~/.ssh/authorized_keys` сервера. |
| `DEPLOY_GHCR_PAT` | secret | нет | PAT с `read:packages`, чтобы сервер тянул приватные образы. |
| `DEPLOY_GHCR_USERNAME` | secret | нет | Имя пользователя ghcr.io для `DEPLOY_GHCR_PAT` (по умолчанию — автор запуска workflow). |
| `DEPLOY_PATH` | variable | нет | Каталог с репозиторием и `.env` на сервере (по умолчанию `/opt/adimarip`). |

Образы, опубликованные через `GITHUB_TOKEN`, по умолчанию приватные. Чтобы
сервер тянул их без PAT, измените visibility пакетов `*-backend` и
`*-frontend` во вкладке Packages репозитория, либо задайте `DEPLOY_GHCR_PAT`.

### Подготовка сервера

1. Клон репозитория в `DEPLOY_PATH` с remote `origin`, указывающим на этот
   репозиторий, и `.env` из раздела «Перед запуском». Пайплайн требует наличия
   `.env`, но не создаёт и не изменяет его.
2. Docker Engine + Compose plugin; каталог для резервных копий
   (по умолчанию `~/adimarip-backups`).
3. Свободный доступ на pull образов ghcr.io (public-пакеты или PAT).

### Ручной запуск и откат

```bash
# Задеплоить конкретный тег образа (например, откат):
ADIMARIP_IMAGE_TAG=v1.2.3 docker compose -f docker_compose.cd.yml up -d
```

После включения CD стенд обслуживается через `docker_compose.cd.yml`;
`docker_compose.prod.yml` остаётся для ручной сборки из исходников (`up -d --build`).
Миграции EF применяются при старте API, как описано выше.
