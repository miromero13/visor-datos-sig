USE VisorDatosSIG;
GO

IF OBJECT_ID(N'dbo.Roles',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Roles(
        IdRol INT IDENTITY(1,1) PRIMARY KEY,
        NombreRol VARCHAR(50) NOT NULL UNIQUE,
        Descripcion VARCHAR(200) NULL,
        Estado BIT NOT NULL CONSTRAINT DF_Roles_Estado DEFAULT(1)
    );
END;
GO

IF OBJECT_ID(N'dbo.UsuariosRoles',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.UsuariosRoles(
        IdUsuarioRol INT IDENTITY(1,1) PRIMARY KEY,
        IdUsuario INT NOT NULL,
        IdRol INT NOT NULL,
        CONSTRAINT FK_UsuariosRoles_Usuarios FOREIGN KEY(IdUsuario)
            REFERENCES dbo.Usuarios(IdUsuario),
        CONSTRAINT FK_UsuariosRoles_Roles FOREIGN KEY(IdRol)
            REFERENCES dbo.Roles(IdRol),
        CONSTRAINT UQ_UsuariosRoles UNIQUE(IdUsuario,IdRol)
    );
END;
GO

MERGE dbo.Roles AS destino
USING (VALUES
 ('Administrador','Administrador del Sistema'),
 ('Catastro','Rol para crear, modificar y eliminar Manzanas, Lotes, Codigo Fijo y Vias'),
 ('Lecturador','Rol para lecturar medidores'),
 ('Cortador','Rol para cortar servicios'),
 ('Reconexion','Rol para la reconnexion por corte')
) AS origen(NombreRol,Descripcion)
ON destino.NombreRol=origen.NombreRol
WHEN MATCHED THEN UPDATE SET Descripcion=origen.Descripcion,Estado=1
WHEN NOT MATCHED THEN INSERT(NombreRol,Descripcion,Estado)
VALUES(origen.NombreRol,origen.Descripcion,1);
GO

-- Sin cuentas precargadas (T35, S11): este script ya no crea usuarios ni les asigna roles. Las cuentas que
-- versiones anteriores crearon (admin, Juan, Pedro) no se borran ni se cambian acá: ver el procedimiento de
-- ScriptDatabase/03_Crear_Usuario.md para desactivarlas.

SELECT r.NombreRol,r.Descripcion,r.Estado
FROM dbo.Roles r
ORDER BY r.NombreRol;
GO
