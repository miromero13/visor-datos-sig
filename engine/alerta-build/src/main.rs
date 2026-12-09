//! Binario `alerta-build` (ver `alerta_build::cli`).

fn main() {
    std::process::exit(alerta_build::cli::main_from(std::env::args_os().collect()));
}
