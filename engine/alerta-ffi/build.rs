//! Genera los bindings P/Invoke de C# con `csbindgen` en
//! `engine/bindings/dotnet/AlertaCore.Native/NativeMethods.g.cs`.
//!
//! El archivo generado se versiona; CI regenera y exige que no cambie.

fn main() {
    println!("cargo:rerun-if-changed=src/lib.rs");
    println!("cargo:rerun-if-changed=build.rs");
    csbindgen::Builder::default()
        .input_extern_file("src/lib.rs")
        .csharp_dll_name("alerta_ffi")
        .csharp_namespace("AlertaCore.Native")
        .csharp_class_name("NativeMethods")
        .csharp_class_accessibility("public")
        .csharp_use_nint_types(true)
        .csharp_generate_const_filter(|name| name.starts_with("ALERTA_"))
        .csharp_file_header("// Generado por engine/alerta-ffi/build.rs (csbindgen). No editar.")
        .generate_csharp_file("../bindings/dotnet/AlertaCore.Native/NativeMethods.g.cs")
        .expect("csbindgen: no se pudo generar NativeMethods.g.cs");
}
