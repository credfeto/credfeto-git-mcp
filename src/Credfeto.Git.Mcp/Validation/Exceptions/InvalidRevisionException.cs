using System;
using System.ComponentModel;

namespace Credfeto.Git.Mcp.Validation.Exceptions;

[Description(
    "Not a valid revision: it must be HEAD, HEAD~N with N from 1 to 100, a commit sha of 7 to 40 hex characters, or a ref name that follows git check-ref-format and does not start with '-'"
)]
public sealed partial class InvalidRevisionException : Exception;
