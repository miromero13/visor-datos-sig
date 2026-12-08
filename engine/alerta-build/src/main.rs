//! Binario `alerta-build` (ver `alerta_build::cli`).

use clap::Parser;

fn main() {
    let args = alerta_build::cli::Args::parse();
    std::process::exit(alerta_build::cli::run(args));
}
