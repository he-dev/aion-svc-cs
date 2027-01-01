using System;

namespace Aion.Data;

/// <summary>Indicates that a supplied value or specification violates a constraint of the data it describes.</summary>
public abstract class DataException(string message) : Exception(message);
