CREATE TABLE IntegrationProxySettings (
    Id INTEGER PRIMARY KEY CHECK (Id = 1),
    TrustedProxyIp TEXT NULL
);