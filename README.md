# Мигратор JSON-конфигураций

Последовательно обновляет конфигурацию до нужной версии по списку правил. Режим <code>--dry-run</code> печатает результат в терминале. Обычный режим записывает новый файл только после выполнения всех шагов. Исходный файл можно использовать для повторного запуска.

Нужен .NET 10 SDK. Создайте файл <code>app.json</code>.

~~~json
{"version":1,"port":8080,"debug":true}
~~~

Опишите шаги в <code>migrations.json</code>. Шаг с полем <code>from</code> увеличивает версию на единицу.

~~~json
[
  {"from":1,"operations":[
    {"op":"rename","path":"port","to":"server.port"},
    {"op":"default","path":"server.host","value":"127.0.0.1"}
  ]},
  {"from":2,"operations":[{"op":"remove","path":"debug"}]}
]
~~~

~~~sh
dotnet run -- app.json migrations.json 3 --dry-run
dotnet run -- app.json migrations.json 3 app-v3.json
~~~

Правила обращаются к полям объектов через точку. <code>rename</code> переносит поле, <code>remove</code> удаляет его, <code>default</code> добавляет значение только при отсутствии ключа. Явный <code>null</code> считается существующим значением. Индексы массивов в путях не поддерживаются.
