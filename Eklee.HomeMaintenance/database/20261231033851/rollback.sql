CREATE TABLE IntegrationProxySettings (
    Id INTEGER PRIMARY KEY CHECK (Id = 1),
    TrustedProxyIp TEXT NULL
);
DELETE FROM SchemaMigrations WHERE Version = '20261231033851';