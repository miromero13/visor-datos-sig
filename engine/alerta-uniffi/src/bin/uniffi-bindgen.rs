//! Generador de bindings de UniFFI (modo biblioteca), solo para el host:
//! `cargo run -p alerta-uniffi --features cli --bin uniffi-bindgen -- generate ...`.

fn main() {
    uniffi::uniffi_bindgen_main()
}
